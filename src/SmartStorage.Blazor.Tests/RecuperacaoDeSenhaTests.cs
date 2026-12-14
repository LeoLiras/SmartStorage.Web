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
using SmartStorage.Shared.Validation;
using SmartStorage.Shared.VO;
using Dialogo = SmartStorage.Blazor.Utils.ShowDialog.ShowDialog;

namespace SmartStorage.Blazor.Tests;

/// <summary>
/// As telas anônimas de e-mail e senha (RF-38, RF-39): o que cada uma manda à API, o aviso igual
/// exista o usuário ou não, a regra de senha repetida na tela e a recusa do link.
/// </summary>
public class RecuperacaoDeSenhaTests : BunitContext, IAsyncLifetime
{
    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    private const string LinkInvalido = "Link inválido ou vencido.";

    private readonly ApiFalsa _api = new();

    private readonly IDialogService _dialogo = Substitute.For<IDialogService>();

    private void Monta()
    {
        var referencia = Substitute.For<IDialogReference>();
        referencia.Result.Returns(Task.FromResult(DialogResult.Ok(true)));
        _dialogo.ShowAsync<Pages.Dialog.Dialog>(default, default, default).ReturnsForAnyArgs(Task.FromResult(referencia));

        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton<IAuthService>(new AuthService(_api.Cliente(), new AuthStateProvider(new LocalStorageFalso()),
            new SessionExpiration(), new VariablesExtensions()));
        Services.AddSingleton(new VariablesExtensions());
        Services.AddSingleton(new Dialogo(_dialogo, new SessionExpiration()));
    }

    private static void Digita<T>(IRenderedComponent<T> cut, string rotulo, string valor) where T : IComponent
        => cut.FindAll("label").First(l => l.TextContent.Trim() == rotulo)
              .Closest(".mud-input-control")!.QuerySelector("input")!.Input(valor);

    private static void Clica<T>(IRenderedComponent<T> cut, string texto) where T : IComponent
        => cut.FindAll("button").First(b => b.TextContent.Trim() == texto).Click();

    private IRenderedComponent<T> Abre<T>(string endereco) where T : IComponent
    {
        Monta();
        Services.GetRequiredService<NavigationManager>().NavigateTo(endereco);
        return Render<T>();
    }

    private bool Pediu(string caminho) => _api.Requisicoes.Any(r => r.Caminho == caminho);

    private string? MensagemDoDialogo()
    {
        var chamada = _dialogo.ReceivedCalls().SingleOrDefault(c => c.GetMethodInfo().Name == nameof(IDialogService.ShowAsync));
        return chamada is null ? null : (string)((DialogParameters)chamada.GetArguments()[1]!)["ContentText"]!;
    }

    #region Esqueci minha senha

    [Fact]
    public void Pedido_manda_o_login_e_avisa_igual_exista_o_usuario_ou_nao()
    {
        _api.Responde(HttpMethod.Post, "api/auth/v1/forgot-password", "", HttpStatusCode.NoContent);
        var cut = Abre<ForgotPassword>("user/forgot-password");

        Digita(cut, "Login ou e-mail", "  maria@example.com ");
        cut.Find("form").Submit();

        cut.WaitForAssertion(() => Assert.Contains("Se o usuário existir e tiver o e-mail confirmado", cut.Markup));
        using var json = _api.JsonDe(HttpMethod.Post, "api/auth/v1/forgot-password");
        Assert.Equal("maria@example.com", json.RootElement.GetProperty("login").GetString());
    }

    [Fact]
    public void Limite_de_tentativas_mostra_o_texto_da_api_e_mantem_o_formulario()
    {
        _api.Responde(HttpMethod.Post, "api/auth/v1/forgot-password",
            "Muitas tentativas. Tente de novo em alguns minutos.", HttpStatusCode.TooManyRequests);
        var cut = Abre<ForgotPassword>("user/forgot-password");

        Digita(cut, "Login ou e-mail", "maria");
        cut.Find("form").Submit();

        cut.WaitForAssertion(() => Assert.Contains("Muitas tentativas. Tente de novo em alguns minutos.", cut.Find(".mud-alert").TextContent));
        Assert.NotEmpty(cut.FindAll("form"));
    }

    #endregion

    #region Redefinir senha

    [Fact]
    public void Link_sem_token_avisa_e_nao_mostra_o_formulario()
    {
        var cut = Abre<ResetPassword>("user/reset-password");

        Assert.Contains(LinkInvalido, cut.Find(".mud-alert").TextContent);
        Assert.Empty(cut.FindAll("input"));
        Assert.Empty(_api.Requisicoes);
    }

    [Theory]
    [InlineData("fraca", "fraca")]
    [InlineData("NovaSenha@1", "OutraSenha@1")]
    public void Senha_fora_da_regra_ou_sem_confirmacao_igual_nao_vai_para_a_api(string senha, string confirmacao)
    {
        var cut = Abre<ResetPassword>("user/reset-password?token=token-do-link");

        Digita(cut, "Senha nova", senha);
        Digita(cut, "Confirmar senha nova", confirmacao);
        Clica(cut, "Salvar senha nova");

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".mud-input-error")));
        Assert.False(Pediu("api/auth/v1/reset-password"));
    }

    [Fact]
    public void Senha_valida_manda_o_token_do_link_e_volta_ao_login_com_aviso()
    {
        _api.Responde(HttpMethod.Post, "api/auth/v1/reset-password", "", HttpStatusCode.NoContent);
        var cut = Abre<ResetPassword>("user/reset-password?token=token-do-link");

        Digita(cut, "Senha nova", "NovaSenha@1");
        Digita(cut, "Confirmar senha nova", "NovaSenha@1");
        Clica(cut, "Salvar senha nova");

        cut.WaitForAssertion(() => Assert.Equal("Senha redefinida. Entre com a senha nova.", MensagemDoDialogo()));
        using var json = _api.JsonDe(HttpMethod.Post, "api/auth/v1/reset-password");
        Assert.Equal(("token-do-link", "NovaSenha@1"),
            (json.RootElement.GetProperty("token").GetString(), json.RootElement.GetProperty("newPassword").GetString()));
    }

    [Theory]
    [InlineData(LinkInvalido, true)]
    [InlineData("A nova senha precisa ser diferente da atual.", false)]
    [InlineData(PasswordPolicy.RuleMessage, false)]
    public void Recusa_da_api_mostra_o_motivo_e_so_o_link_recusado_oferece_outro(string motivo, bool ofereceOutro)
    {
        _api.Responde(HttpMethod.Post, "api/auth/v1/reset-password", motivo, HttpStatusCode.BadRequest);
        var cut = Abre<ResetPassword>("user/reset-password?token=token-do-link");

        Digita(cut, "Senha nova", "NovaSenha@1");
        Digita(cut, "Confirmar senha nova", "NovaSenha@1");
        Clica(cut, "Salvar senha nova");

        cut.WaitForAssertion(() => Assert.Contains(motivo, cut.Find(".mud-alert").TextContent));
        Assert.Equal(ofereceOutro, cut.FindAll("a").Any(a => a.TextContent.Trim() == "Pedir um link novo"));
        Assert.Null(MensagemDoDialogo());
        Assert.NotEmpty(cut.FindAll("input"));
    }

    #endregion

    #region Confirmar e-mail

    [Fact]
    public void Link_valido_confirma_ao_abrir()
    {
        _api.Responde(HttpMethod.Post, "api/auth/v1/confirm-email", "", HttpStatusCode.NoContent);

        var cut = Abre<ConfirmEmail>("user/confirm-email?token=token-do-link");

        cut.WaitForAssertion(() => Assert.Contains("E-mail confirmado. Você já pode entrar.", cut.Markup));
        using var json = _api.JsonDe(HttpMethod.Post, "api/auth/v1/confirm-email");
        Assert.Equal("token-do-link", json.RootElement.GetProperty("token").GetString());
    }

    [Fact]
    public void Link_recusado_mostra_o_motivo_da_api()
    {
        _api.Responde(HttpMethod.Post, "api/auth/v1/confirm-email", LinkInvalido, HttpStatusCode.BadRequest);

        var cut = Abre<ConfirmEmail>("user/confirm-email?token=token-usado");

        cut.WaitForAssertion(() => Assert.Contains(LinkInvalido, cut.Find(".mud-alert").TextContent));
        Assert.DoesNotContain("E-mail confirmado", cut.Markup);
    }

    [Fact]
    public void Link_sem_token_nao_chama_a_api()
    {
        var cut = Abre<ConfirmEmail>("user/confirm-email");

        cut.WaitForAssertion(() => Assert.Contains(LinkInvalido, cut.Find(".mud-alert").TextContent));
        Assert.Empty(_api.Requisicoes);
    }

    #endregion

    #region Login

    [Fact]
    public void Login_oferece_a_recuperacao_de_senha()
    {
        var cut = Abre<Login>("");

        Assert.Contains(cut.FindAll("a"), a => a.TextContent.Trim() == "Esqueci minha senha" && a.GetAttribute("href") == "user/forgot-password");
    }

    [Fact]
    public void Email_pendente_no_login_troca_o_dialogo_pelo_reenvio_da_confirmacao()
    {
        _api.Responde(HttpMethod.Post, "api/auth/v1/signin", "E-mail não confirmado.", HttpStatusCode.BadRequest)
            .Responde(HttpMethod.Post, "api/auth/v1/resend-confirmation", "", HttpStatusCode.NoContent);
        var cut = Abre<Login>("");

        Digita(cut, "Login", "maria");
        Digita(cut, "Senha", "Senha@123");
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.Contains("Seu e-mail ainda não foi confirmado.", cut.Markup));
        Assert.Null(MensagemDoDialogo());

        // Mesmo que o campo mude, o reenvio vai para o login recusado.
        Digita(cut, "Login", "outro");
        Clica(cut, "Reenviar e-mail de confirmação");

        cut.WaitForAssertion(() => Assert.Contains("Se houver um e-mail aguardando confirmação, enviamos um link novo.", cut.Markup));
        using var json = _api.JsonDe(HttpMethod.Post, "api/auth/v1/resend-confirmation");
        Assert.Equal("maria", json.RootElement.GetProperty("username").GetString());
    }

    #endregion
}
