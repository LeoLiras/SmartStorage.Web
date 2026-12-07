using System.Net;
using System.Net.Http;
using System.Security.Claims;
using Bunit;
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
using SmartStorage.Shared.VO;
using Dialogo = SmartStorage.Blazor.Utils.ShowDialog.ShowDialog;

namespace SmartStorage.Blazor.Tests;

/// <summary>
/// Os cards de usuário do administrador desativam e reativam pelo PATCH {userId}/active, com
/// confirmação antes (RF-46). O card acompanha a resposta da API, e a recusa vira aviso.
/// </summary>
public class AtivacaoDeUsuarioTests : BunitContext, IAsyncLifetime
{
    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    private const string Usuarios = "api/auth/v1";

    private IDialogService _dialogo = null!;

    private ApiFalsa Monta(bool confirma = true)
    {
        var api = new ApiFalsa()
            .Responde(HttpMethod.Get, $"{Usuarios}/my-account", new { id = 1, username = "admin", fullName = "Administrador", type = 1, active = true })
            .Responde(HttpMethod.Get, Usuarios, new object[]
            {
                new { id = 1, username = "admin", fullName = "Administrador", type = 1, active = true },
                new { id = 3, username = "maria", fullName = "Maria Souza", type = 0, active = true },
                new { id = 4, username = "joao", fullName = "João Lima", type = 0, active = false },
            })
            .Responde(HttpMethod.Patch, $"{Usuarios}/3/active", new { id = 3, username = "maria", fullName = "Maria Souza", type = 0, active = false })
            .Responde(HttpMethod.Patch, $"{Usuarios}/4/active", new { id = 4, username = "joao", fullName = "João Lima", type = 0, active = true });

        _dialogo = Substitute.For<IDialogService>();
        var referencia = Substitute.For<IDialogReference>();
        referencia.Result.Returns(Task.FromResult<DialogResult?>(confirma ? DialogResult.Ok(true) : DialogResult.Cancel()));
        _dialogo.ShowAsync<Pages.Dialog.Dialog>(default, default, default).ReturnsForAnyArgs(Task.FromResult(referencia));

        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton<IAuthService>(new AuthService(api.Cliente(), new AuthStateProvider(Substitute.For<IJSRuntime>()), new SessionExpiration(), new VariablesExtensions()));
        Services.AddSingleton(new VariablesExtensions { User = new UserAccountVO { Id = 1, Username = "admin" } });
        Services.AddSingleton(new Dialogo(_dialogo, new SessionExpiration()));
        AddAuthorization().SetAuthorized("admin").SetRoles("Administrador").SetClaims(new Claim("unique_name", "admin"));

        return api;
    }

    private IRenderedComponent<Account> Abre()
    {
        var cut = Render<Account>();
        cut.WaitForAssertion(() => Assert.Contains("Maria Souza", cut.Markup));
        return cut;
    }

    private static AngleSharp.Dom.IElement Botao(IRenderedComponent<Account> cut, string rotulo)
        => cut.Find($"button[aria-label='{rotulo}']");

    private string UltimaMensagem()
    {
        var chamada = _dialogo.ReceivedCalls().Last(c => c.GetMethodInfo().Name == nameof(IDialogService.ShowAsync));
        return (string)((DialogParameters)chamada.GetArguments()[1]!)["ContentText"]!;
    }

    [Fact]
    public void Card_do_usuario_inativo_mostra_o_aviso_e_o_botao_de_reativar()
    {
        Monta();

        var cut = Abre();

        Assert.Single(cut.FindAll("button[aria-label='Desativar Maria Souza']"));
        Assert.Single(cut.FindAll("button[aria-label='Reativar João Lima']"));
        Assert.Single(cut.FindAll(".app-chip-error"), c => c.TextContent == "Inativo");
    }

    [Fact]
    public void Desativar_envia_active_false_e_o_card_passa_a_inativo()
    {
        var api = Monta();
        var cut = Abre();

        Botao(cut, "Desativar Maria Souza").Click();

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("button[aria-label='Reativar Maria Souza']")));
        var corpo = api.JsonDe(HttpMethod.Patch, $"{Usuarios}/3/active").RootElement;
        Assert.Equal(new[] { "active" }, corpo.EnumerateObject().Select(c => c.Name));
        Assert.False(corpo.GetProperty("active").GetBoolean());
        Assert.Equal(2, cut.FindAll(".app-chip-error").Count);
        Assert.Equal("Usuário desativado com sucesso.", UltimaMensagem());
    }

    [Fact]
    public void Reativar_envia_active_true()
    {
        var api = Monta();
        var cut = Abre();

        Botao(cut, "Reativar João Lima").Click();

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("button[aria-label='Desativar João Lima']")));
        Assert.True(api.JsonDe(HttpMethod.Patch, $"{Usuarios}/4/active").RootElement.GetProperty("active").GetBoolean());
        Assert.Empty(cut.FindAll(".app-chip-error"));
    }

    [Fact]
    public void Sem_confirmar_nada_e_enviado()
    {
        var api = Monta(confirma: false);
        var cut = Abre();

        Botao(cut, "Desativar Maria Souza").Click();

        Assert.DoesNotContain(api.Requisicoes, r => r.Metodo == HttpMethod.Patch);
        Assert.Single(cut.FindAll("button[aria-label='Desativar Maria Souza']"));
    }

    [Fact]
    public void Recusa_da_api_vira_aviso_e_o_card_continua_ativo()
    {
        var api = Monta();
        api.Responde(HttpMethod.Patch, $"{Usuarios}/3/active", "Usuário não encontrado com o ID informado", HttpStatusCode.BadRequest);
        var cut = Abre();

        Botao(cut, "Desativar Maria Souza").Click();

        cut.WaitForAssertion(() => Assert.Equal("Falha ao desativar o usuário\nUsuário não encontrado com o ID informado", UltimaMensagem()));
        Assert.Single(cut.FindAll("button[aria-label='Desativar Maria Souza']"));
    }
}
