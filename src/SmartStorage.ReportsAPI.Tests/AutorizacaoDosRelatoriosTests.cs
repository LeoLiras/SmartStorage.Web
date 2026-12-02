using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Routing;
using SmartStorage.ReportsAPI.Controllers;

namespace SmartStorage.ReportsAPI.Tests;

// Sem subir a API: o pipeline exigiria banco para a checagem da sessão. A reflexão basta
// para pegar uma action nova que esqueça o [Authorize] e exponha as vendas sem token.
public class AutorizacaoDosRelatoriosTests
{
    private static IEnumerable<MethodInfo> Actions() => typeof(ReportsController)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any());

    [Fact]
    public void O_controller_expoe_os_dois_exports_e_o_dashboard()
    {
        var rotas = Actions()
            .SelectMany(m => m.GetCustomAttributes<HttpMethodAttribute>())
            .Select(a => a.Template)
            .OrderBy(t => t);

        Assert.Equal(new[] { "dashboard", "export-excel", "export-pdf" }, rotas);
    }

    [Fact]
    public void Toda_action_exige_token_e_nenhuma_e_anonima()
    {
        var controllerAutorizado = typeof(ReportsController).GetCustomAttributes<AuthorizeAttribute>().Any();

        foreach (var action in Actions())
        {
            Assert.True(controllerAutorizado || action.GetCustomAttributes<AuthorizeAttribute>().Any(),
                $"{action.Name} não tem [Authorize].");
            Assert.False(action.GetCustomAttributes<AllowAnonymousAttribute>().Any(),
                $"{action.Name} aceita requisição anônima.");
        }
    }
}
