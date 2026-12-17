using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Routing;
using SmartStorage.AIAPI.Controllers;
using SmartStorage.AIAPI.Repository.Interfaces;
using SmartStorage.Shared.Validation;
using SmartStorage.Shared.VO.AiService;

namespace SmartStorage.AIAPI.Tests;

// Sem subir a API: o pipeline exigiria banco para a checagem da sessão. A reflexão basta
// para pegar uma action nova que esqueça o [Authorize] e mande as vendas à IA sem token.
public class AiControllerTests
{
    private static IEnumerable<MethodInfo> Actions() => typeof(AiController)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any());

    [Fact]
    public void Toda_action_exige_token_e_nenhuma_e_anonima()
    {
        var controllerAutorizado = typeof(AiController).GetCustomAttributes<AuthorizeAttribute>().Any();

        Assert.NotEmpty(Actions());

        foreach (var action in Actions())
        {
            Assert.True(controllerAutorizado || action.GetCustomAttributes<AuthorizeAttribute>().Any(),
                $"{action.Name} não tem [Authorize].");
            Assert.False(action.GetCustomAttributes<AllowAnonymousAttribute>().Any(),
                $"{action.Name} aceita requisição anônima.");
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Pergunta_vazia_e_recusada_sem_chegar_a_ia(string pergunta)
    {
        var ia = new IaFalsa();

        var erro = await Assert.ThrowsAsync<BusinessException>(
            () => new AiController(ia).AnalyseSalesWithAI(new AiRequest { aiQuestion = pergunta }));

        Assert.Equal("O texto da requisição é obrigatório.", erro.Message);
        Assert.Empty(ia.Perguntas);
    }

    private class IaFalsa : IAiRepository
    {
        public List<string> Perguntas { get; } = new();

        public Task<string> CallAISales(string text)
        {
            Perguntas.Add(text);
            return Task.FromResult("resposta");
        }
    }
}
