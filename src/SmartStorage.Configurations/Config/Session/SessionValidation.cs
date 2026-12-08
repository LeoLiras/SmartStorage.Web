using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using SmartStorage.Shared.Auth;

namespace SmartStorage.Configurations.Config
{
    public static class SessionValidation
    {
        // O token que não traz carimbo (os emitidos antes da #33) também é recusado: depois do
        // deploy, todo mundo entra de novo uma vez.
        public static bool IsCurrent(string tokenStamp, UserSessionState session)
            => session is { Active: true, CompanyActive: true }
               && Guid.TryParse(tokenStamp, out var stamp)
               && stamp == session.SessionStamp;

        // Banco a cada requisição, e não cache, porque a sessão precisa cair na hora em que o usuário
        // é excluído, desativado ou tem o carimbo trocado, ou a empresa dele é desativada (RF-46, RF-37, D-29).
        public static async Task ValidateAsync(TokenValidatedContext context)
        {
            var username = context.Principal?.Identity?.Name;

            if (string.IsNullOrWhiteSpace(username))
            {
                context.Fail("Token sem usuário.");
                return;
            }

            // Sem a empresa não há por onde filtrar. O token emitido antes da #28 também cai aqui;
            // o refresh, que não passa por esta checagem, emite um novo já com a empresa.
            if (!CompanyClaims.TryParseCompanyId(context.Principal.FindFirst(CompanyClaims.CompanyId)?.Value, out _))
            {
                context.Fail("Token sem empresa.");
                return;
            }

            var store = context.HttpContext.RequestServices.GetRequiredService<IUserSessionStore>();
            var session = await store.FindAsync(username, context.HttpContext.RequestAborted);

            if (!IsCurrent(context.Principal.FindFirst(SessionClaims.SessionStamp)?.Value, session))
                context.Fail("Sessão encerrada.");
        }
    }
}
