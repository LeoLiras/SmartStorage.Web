using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

namespace SmartStorage.AuthenticationAPI.Utils
{
    /// <summary>
    /// Limite de tentativas dos endpoints anônimos de e-mail e senha, por IP (RN-35, D-39). O
    /// limite de e-mails por usuário fica no serviço, contado no banco, para responder igual
    /// exista o usuário ou não.
    /// </summary>
    public static class AnonymousRateLimit
    {
        public const string PolicyName = "anonymous-email";

        public const int PermitLimit = 5;

        public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

        public const string RejectedMessage = "Muitas tentativas. Tente de novo em alguns minutos.";

        public static IServiceCollection AddAnonymousRateLimit(this IServiceCollection services)
        {
            return services.AddRateLimiter(options =>
            {
                // Uma política só para os quatro endpoints: as tentativas somam entre eles, para
                // ninguém ter cinco por minuto em cada um.
                options.AddPolicy(PolicyName, context => RateLimitPartition.GetFixedWindowLimiter(
                    ClientIp(context),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = PermitLimit,
                        Window = Window,
                        QueueLimit = 0
                    }));

                // Texto puro, como as recusas de regra, para a tela mostrar o motivo.
                options.OnRejected = async (context, cancellationToken) =>
                {
                    context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    await context.HttpContext.Response.WriteAsync(RejectedMessage, cancellationToken);
                };
            });
        }

        // Pelo gateway, o RemoteIpAddress é o dele, e todo mundo cairia no mesmo limite: o IP do
        // cliente vem no X-Forwarded-For que as rotas anônimas do gateway preenchem. Quem chama a
        // API direto, sem o gateway, pode forjar o cabeçalho; a porta dela é publicada só para o
        // desenvolvimento.
        internal static string ClientIp(HttpContext context)
        {
            var forwarded = context.Request.Headers["X-Forwarded-For"].ToString();

            if (!string.IsNullOrWhiteSpace(forwarded))
                return forwarded.Split(',')[0].Trim();

            return context.Connection.RemoteIpAddress?.ToString() ?? "desconhecido";
        }
    }
}
