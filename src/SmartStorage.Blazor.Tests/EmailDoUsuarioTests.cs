using System.Net;
using System.Net.Http;
using System.Security.Claims;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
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
/// O e-mail nas telas de usuário (RF-38): obrigatório no cadastro, trocado pela edição e pela
/// própria conta só quando muda, com a situação e o reenvio da confirmação na conta e na lista,
/// e o aviso na própria conta de quem ainda não tem e-mail.
/// </summary>
public class EmailDoUsuarioTests : BunitContext, IAsyncLifetime
{
    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    private const string Usuarios = "api/auth/v1";

    private const string Reenvio = "api/auth/v1/resend-confirmation";

    private readonly ApiFalsa _api = new();

    private readonly IDialogService _dialogo = Substitute.For<IDialogService>();

    private VariablesExtensions _app = null!;

    private static object Maria(string? email = "maria@example.com", bool confirmado = true, string? pendente = null)
        => new { id = 3, username = "maria", fullName = "Maria Souza", type = 0, active = true, email, emailConfirmed = confirmado, pendingEmail = pendente };

    private void Monta(string username, string papel, long logadoId)
    {
        var referencia = Substitute.For<IDialogReference>();
        referencia.Result.Returns(Task.FromResult<DialogResult?>(DialogResult.Ok(true)));
        _dialogo.ShowAsync<Pages.Dialog.Dialog>(default, default, default).ReturnsForAnyArgs(Task.FromResult(referencia));

        _app = new VariablesExtensions { User = new UserAccountVO { Id = logadoId, Username = username } };

        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton<IAuthService>(new AuthService(_api.Cliente(), new AuthStateProvider(Substitute.For<IJSRuntime>()), new SessionExpiration(), _app));
        Services.AddSingleton(_app);
        Services.AddSingleton(new Dialogo(_dialogo, new SessionExpiration()));
        AddAuthorization().SetAuthorized(username).SetRoles(papel).SetClaims(new Claim("unique_name", username));
    }

    private IRenderedComponent<EditUser> AdministradorEditaMaria(object maria)
    {
        _api.Responde(HttpMethod.Get, $"{Usuarios}/3", maria)
            .Responde(HttpMethod.Post, $"{Usuarios}/update-credentials/3", maria);
        Monta("admin", "Administrador", 1);
        var cut = Render<EditUser>(p => p.Add(e => e.UserId, 3L));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("input")));
        return cut;
    }

    private static void Preenche<T>(IRenderedComponent<T> cut, string rotulo, string valor) where T : IComponent
        => cut.FindAll(".mud-input-control")
              .Single(c => c.QuerySelector("label")?.TextContent.Trim() == rotulo)
              .QuerySelector("input")!
              .Change(valor);

    private static void Clica<T>(IRenderedComponent<T> cut, string texto) where T : IComponent
        => cut.FindAll("button").First(b => b.TextContent.Trim() == texto).Click();

    private string? UltimaMensagem()
    {
        var chamada = _dialogo.ReceivedCalls().LastOrDefault(c => c.GetMethodInfo().Name == nameof(IDialogService.ShowAsync));
        return chamada is null ? null : (string)((DialogParameters)chamada.GetArguments()[1]!)["ContentText"]!;
    }

    private static string ValorDo<T>(IRenderedComponent<T> cut, string rotulo) where T : IComponent
        => cut.FindAll(".mud-input-control")
              .Single(c => c.QuerySelector("label")?.TextContent.Trim() == rotulo)
              .QuerySelector("input")!.GetAttribute("value") ?? "";

    #region Cadastro

    [Fact]
    public void Cadastro_envia_o_e_mail_digitado()
    {
        _api.Responde(HttpMethod.Post, $"{Usuarios}/create", new { fullname = "Maria Souza", username = "maria", type = 0 });
        Monta("admin", "Administrador", 1);
        var cut = Render<Register>();

        Preenche(cut, "Nome Completo", "Maria Souza");
        Preenche(cut, "Login", "maria");
        Preenche(cut, "E-mail", "maria@example.com");
        Preenche(cut, "Senha", "Senha@123");
        Preenche(cut, "Confirmar Senha", "Senha@123");
        Clica(cut, "Cadastrar");

        cut.WaitForAssertion(() => Assert.Contains(_api.Requisicoes, r => r.Caminho == $"{Usuarios}/create"));
        Assert.Equal("maria@example.com", _api.JsonDe(HttpMethod.Post, $"{Usuarios}/create").RootElement.GetProperty("email").GetString());
    }

    [Theory]
    [InlineData("", EmailPolicy.RequiredMessage)]
    [InlineData("maria", EmailPolicy.InvalidMessage)]
    public void Cadastro_sem_e_mail_valido_nao_envia(string email, string mensagem)
    {
        Monta("admin", "Administrador", 1);
        var cut = Render<Register>();

        Preenche(cut, "Nome Completo", "Maria Souza");
        Preenche(cut, "Login", "maria");
        Preenche(cut, "E-mail", email);
        Preenche(cut, "Senha", "Senha@123");
        Preenche(cut, "Confirmar Senha", "Senha@123");
        Clica(cut, "Cadastrar");

        cut.WaitForAssertion(() => Assert.Contains(mensagem, cut.Markup));
        Assert.Empty(_api.Requisicoes);
    }

    #endregion

    #region Edição

    [Fact]
    public void Edicao_mostra_o_e_mail_e_nao_o_envia_sem_mudanca()
    {
        var cut = AdministradorEditaMaria(Maria());

        Assert.Equal("maria@example.com", ValorDo(cut, "E-mail"));
        Assert.Contains("E-mail confirmado", cut.Markup);
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Trim() == "Reenviar confirmação");

        Clica(cut, "Atualizar");

        cut.WaitForAssertion(() => Assert.Contains(_api.Requisicoes, r => r.Caminho == $"{Usuarios}/update-credentials/3"));
        Assert.False(_api.JsonDe(HttpMethod.Post, $"{Usuarios}/update-credentials/3").RootElement.TryGetProperty("email", out _));
    }

    [Fact]
    public void Administrador_troca_o_e_mail_e_o_aviso_diz_para_onde_foi_o_link()
    {
        var cut = AdministradorEditaMaria(Maria());

        Preenche(cut, "E-mail", "  maria.nova@example.com ");
        Clica(cut, "Atualizar");

        cut.WaitForAssertion(() => Assert.Contains(_api.Requisicoes, r => r.Caminho == $"{Usuarios}/update-credentials/3"));
        Assert.Equal("maria.nova@example.com",
            _api.JsonDe(HttpMethod.Post, $"{Usuarios}/update-credentials/3").RootElement.GetProperty("email").GetString());
        cut.WaitForAssertion(() => Assert.Equal(
            "Usuário atualizado com sucesso.\nEnviamos o link de confirmação para maria.nova@example.com.", UltimaMensagem()));
    }

    [Fact]
    public void E_mail_invalido_na_edicao_nao_envia()
    {
        var cut = AdministradorEditaMaria(Maria());

        Preenche(cut, "E-mail", "maria");
        Clica(cut, "Atualizar");

        cut.WaitForAssertion(() => Assert.Contains(EmailPolicy.InvalidMessage, cut.Markup));
        Assert.DoesNotContain(_api.Requisicoes, r => r.Caminho == $"{Usuarios}/update-credentials/3");
    }

    [Fact]
    public void Propria_conta_troca_o_e_mail_pelo_my_account()
    {
        _api.Responde(HttpMethod.Get, $"{Usuarios}/my-account", Maria())
            .Responde(HttpMethod.Put, $"{Usuarios}/my-account", Maria(pendente: "maria.nova@example.com"));
        Monta("maria", "Usuario", 3);
        var cut = Render<EditUser>(p => p.Add(e => e.UserId, 3L));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("input")));

        Preenche(cut, "Senha atual", "Maria@1234");
        Preenche(cut, "E-mail", "maria.nova@example.com");
        Clica(cut, "Atualizar");

        cut.WaitForAssertion(() => Assert.Contains(_api.Requisicoes, r => r.Metodo == HttpMethod.Put));
        Assert.Equal("maria.nova@example.com",
            _api.JsonDe(HttpMethod.Put, $"{Usuarios}/my-account").RootElement.GetProperty("email").GetString());
    }

    [Fact]
    public void Troca_pendente_mostra_o_endereco_novo_e_reenvia_o_link()
    {
        _api.Responde(HttpMethod.Post, Reenvio, "", HttpStatusCode.NoContent);
        var cut = AdministradorEditaMaria(Maria(pendente: "maria.nova@example.com"));

        Assert.Contains("Aguardando a confirmação de maria.nova@example.com; até lá, vale o atual.", cut.Markup);
        Assert.Contains("Troca pendente", cut.Markup);

        Clica(cut, "Reenviar confirmação");

        cut.WaitForAssertion(() => Assert.Equal(
            "Se o e-mail estiver aguardando confirmação, enviamos um link novo. Ele vale 24 horas.", UltimaMensagem()));
        Assert.Equal("maria", _api.JsonDe(HttpMethod.Post, Reenvio).RootElement.GetProperty("username").GetString());
    }

    [Fact]
    public void Limite_de_tentativas_no_reenvio_aparece_no_dialogo()
    {
        _api.Responde(HttpMethod.Post, Reenvio, "Muitas tentativas. Tente de novo em alguns minutos.", HttpStatusCode.TooManyRequests);
        var cut = AdministradorEditaMaria(Maria(confirmado: false));

        Clica(cut, "Reenviar confirmação");

        cut.WaitForAssertion(() => Assert.Equal(
            "Falha ao reenviar a confirmação.\nMuitas tentativas. Tente de novo em alguns minutos.", UltimaMensagem()));
    }

    [Theory]
    [InlineData(true, null, true)]
    [InlineData(true, "maria@example.com", false)]
    [InlineData(false, null, false)]
    public void So_a_propria_conta_sem_e_mail_ve_o_aviso(bool propria, string? email, bool aviso)
    {
        var maria = Maria(email, confirmado: email is not null);
        _api.Responde(HttpMethod.Get, $"{Usuarios}/my-account", maria).Responde(HttpMethod.Get, $"{Usuarios}/3", maria);
        Monta(propria ? "maria" : "admin", propria ? "Usuario" : "Administrador", propria ? 3 : 1);

        var cut = Render<EditUser>(p => p.Add(e => e.UserId, 3L));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("input")));

        Assert.Equal(aviso, cut.Markup.Contains("Você ainda não tem e-mail cadastrado."));
    }

    #endregion

    #region Lista de usuários

    [Fact]
    public void Lista_mostra_a_situacao_e_so_oferece_reenvio_a_quem_espera_confirmacao()
    {
        _api.Responde(HttpMethod.Get, Usuarios, new object[]
            {
                new { id = 1, username = "admin", fullName = "Administrador", type = 1, active = true, email = "admin@example.com", emailConfirmed = true },
                new { id = 4, username = "confirmado", fullName = "Confirmado", type = 0, active = true, email = "c@example.com", emailConfirmed = true },
                new { id = 5, username = "pendente", fullName = "Pendente", type = 0, active = true, email = "p@example.com", emailConfirmed = false },
                new { id = 6, username = "trocando", fullName = "Trocando", type = 0, active = true, email = "t@example.com", emailConfirmed = true, pendingEmail = "t2@example.com" },
                new { id = 7, username = "antigo", fullName = "Antigo", type = 0, active = true },
            })
            .Responde(HttpMethod.Post, Reenvio, "", HttpStatusCode.NoContent);
        Monta("admin", "Administrador", 1);
        _app.User = new UserAccountVO { Id = 1, Username = "admin", FullName = "Administrador", Email = "admin@example.com", EmailConfirmed = true };
        _api.Responde(HttpMethod.Get, $"{Usuarios}/my-account", new { id = 1, username = "admin", fullName = "Administrador", type = 1, active = true, email = "admin@example.com", emailConfirmed = true });

        var cut = Render<Account>();
        cut.WaitForAssertion(() => Assert.Equal(4, cut.FindAll(".app-user-card").Count));

        string Situacao(string nome) => string.Join(" ", cut.FindAll(".app-user-card")
            .Single(c => c.TextContent.Contains(nome)).QuerySelectorAll(".app-chip").Select(c => c.TextContent.Trim()));
        bool Reenvia(string nome) => cut.FindAll(".app-user-card").Single(c => c.TextContent.Contains(nome))
            .QuerySelectorAll("button").Any(b => b.TextContent.Trim() == "Reenviar confirmação");

        Assert.Contains("E-mail confirmado", Situacao("Confirmado"));
        Assert.Contains("E-mail pendente", Situacao("Pendente"));
        Assert.Contains("Troca pendente", Situacao("Trocando"));
        Assert.Contains("Sem e-mail", Situacao("Antigo"));
        Assert.Equal((false, true, true, false), (Reenvia("Confirmado"), Reenvia("Pendente"), Reenvia("Trocando"), Reenvia("Antigo")));

        cut.FindAll(".app-user-card").Single(c => c.TextContent.Contains("Pendente"))
            .QuerySelectorAll("button").First(b => b.TextContent.Trim() == "Reenviar confirmação").Click();

        cut.WaitForAssertion(() => Assert.Contains(_api.Requisicoes, r => r.Caminho == Reenvio));
        Assert.Equal("pendente", _api.JsonDe(HttpMethod.Post, Reenvio).RootElement.GetProperty("username").GetString());
    }

    #endregion
}
