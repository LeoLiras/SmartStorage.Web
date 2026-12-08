using System.Net;
using System.Net.Http;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using SmartStorage.Blazor.Authentication;
using SmartStorage.Blazor.Pages.Authentication;
using SmartStorage.Blazor.Provider;
using SmartStorage.Blazor.Services;
using SmartStorage.Blazor.Services.IServices;
using SmartStorage.Blazor.Utils.Variables;
using SmartStorage.Shared.VO;
using Dialogo = SmartStorage.Blazor.Utils.ShowDialog.ShowDialog;

namespace SmartStorage.Blazor.Tests;

public class LoginTests : BunitContext, IAsyncLifetime
{
    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    private IAuthService Monta()
    {
        var auth = Substitute.For<IAuthService>();

        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton(auth);
        Services.AddSingleton(new VariablesExtensions());
        Services.AddSingleton(new Dialogo(Substitute.For<IDialogService>(), new SessionExpiration()));

        return auth;
    }

    private static void Digita(IRenderedComponent<Login> cut, string rotulo, string valor)
        => cut.FindAll("label").First(l => l.TextContent.Trim() == rotulo)
              .Closest(".mud-input-control")!.QuerySelector("input")!.Input(valor);

    [Fact]
    public void Enviar_o_formulario_faz_login_com_o_que_foi_digitado()
    {
        var auth = Monta();
        var cut = Render<Login>();

        Digita(cut, "Login", "admin");
        Digita(cut, "Senha", "Senha123");
        cut.Find("form").Submit();

        auth.Received(1).Login(Arg.Is<UserVO>(u => u.Username == "admin" && u.Password == "Senha123"));
    }

    // Os corpos são os da API: a recusa de regra sai em texto puro, e o 401, como ProblemDetails.
    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "Empresa inativa.", "Falha no login.\nEmpresa inativa.")]
    [InlineData(HttpStatusCode.Unauthorized, """{"title":"Unauthorized","status":401}""", "Falha no login.\nUsuário ou senha incorreto(s).")]
    public void Recusa_do_login_mostra_o_motivo(HttpStatusCode status, string corpo, string mensagem)
    {
        var dialogo = Substitute.For<IDialogService>();
        var referencia = Substitute.For<IDialogReference>();
        referencia.Result.Returns(Task.FromResult(DialogResult.Ok(true)));
        dialogo.ShowAsync<Pages.Dialog.Dialog>(default, default, default).ReturnsForAnyArgs(Task.FromResult(referencia));

        var api = new ApiFalsa().Responde(HttpMethod.Post, "api/auth/v1/signin", corpo, status);
        var storage = new LocalStorageFalso();

        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton<IAuthService>(new AuthService(api.Cliente(), new AuthStateProvider(storage), new SessionExpiration(), new VariablesExtensions()));
        Services.AddSingleton(new VariablesExtensions());
        Services.AddSingleton(new Dialogo(dialogo, new SessionExpiration()));

        var cut = Render<Login>();
        Digita(cut, "Login", "maria");
        Digita(cut, "Senha", "Senha@123");
        cut.Find("form").Submit();

        cut.WaitForAssertion(() => Assert.Contains(dialogo.ReceivedCalls(), c => c.GetMethodInfo().Name == nameof(IDialogService.ShowAsync)));
        var chamada = dialogo.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IDialogService.ShowAsync));
        Assert.Equal(mensagem, (string)((DialogParameters)chamada.GetArguments()[1]!)["ContentText"]!);
        Assert.Empty(storage.Itens);
    }

    [Fact]
    public void Login_mostra_o_icone_da_marca()
    {
        Monta();
        var cut = Render<Login>();

        var icone = cut.Find(".brand img.brand-mark");
        Assert.Equal("favicon.svg", icone.GetAttribute("src"));
        Assert.Contains("Smart Storage", cut.Find(".brand").TextContent);
    }

    [Fact]
    public void Formulario_sem_senha_nao_chama_o_login()
    {
        var auth = Monta();
        var cut = Render<Login>();

        Digita(cut, "Login", "admin");
        cut.Find("form").Submit();

        auth.DidNotReceiveWithAnyArgs().Login(default!);
        Assert.Equal("Entrar", cut.Find("button[type=submit]").TextContent.Trim());
    }
}
