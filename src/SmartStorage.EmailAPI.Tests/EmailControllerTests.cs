using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using NSubstitute;
using SmartStorage.EmailAPI.Controllers;
using SmartStorage.EmailAPI.Repository.Interfaces;
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.Validation;
using SmartStorage_Shared.VO;

namespace SmartStorage.EmailAPI.Tests;

// Sem subir a API: o pipeline exigiria banco para a checagem da sessão e RabbitMQ para o
// consumidor. A reflexão basta para pegar uma action nova que esqueça o [Authorize].
public class EmailControllerTests
{
    private static IEnumerable<MethodInfo> Actions() => typeof(EmailController)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any());

    [Fact]
    public void Toda_action_exige_administrador_e_nenhuma_e_anonima()
    {
        foreach (var action in Actions())
        {
            Assert.Contains(action.GetCustomAttributes<AuthorizeAttribute>(), a => a.Roles == Role.Admin);
            Assert.False(action.GetCustomAttributes<AllowAnonymousAttribute>().Any(),
                $"{action.Name} aceita requisição anônima.");
        }
    }

    [Fact]
    public async Task Produto_ausente_e_recusado_sem_enviar_e_mail()
    {
        var repository = Substitute.For<IEmailRepository>();
        var controller = new EmailController(repository);

        var erro = await Assert.ThrowsAsync<BusinessException>(() => controller.SendNewProjectEmail(null));

        Assert.Equal("É necessário fornecer dados do produto.", erro.Message);
        await repository.DidNotReceiveWithAnyArgs().NewProductEmail(default);
    }

    [Fact]
    public async Task Produto_informado_vai_para_o_envio()
    {
        var repository = Substitute.For<IEmailRepository>();
        var controller = new EmailController(repository);
        var produto = new ProductVO { Name = "Caneta" };

        var resposta = await controller.SendNewProjectEmail(produto);

        Assert.IsType<OkResult>(resposta);
        await repository.Received(1).NewProductEmail(produto);
    }
}
