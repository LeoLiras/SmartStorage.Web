using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Claims;
using Bunit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using SmartStorage.Blazor.Authentication;
using SmartStorage.Blazor.Pages.Company;
using SmartStorage.Blazor.Provider;
using SmartStorage.Blazor.Services;
using SmartStorage.Blazor.Services.IServices;
using SmartStorage.Blazor.Utils.Variables;
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.Validation;
using Dialogo = SmartStorage.Blazor.Utils.ShowDialog.ShowDialog;

namespace SmartStorage.Blazor.Tests;

/// <summary>
/// O administrador geral cadastra, desativa, reativa e redefine a senha dos administradores de uma
/// empresa (RF-49): a lista e o cadastro vão para a rota da empresa, e o resto, para as de usuário.
/// </summary>
public class AdministradoresDaEmpresaTests : BunitContext, IAsyncLifetime
{
    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    private const string Empresa = "api/companies/v1/2";
    private const string Admins = Empresa + "/admins";
    private const string Ativa = "api/auth/v1/7/active";
    private const string Senha = "api/auth/v1/7/password";

    private readonly IDialogService _dialogo = Substitute.For<IDialogService>();

    private static object Admin(int id, string username, string nome, bool ativo = true, bool confirmado = true)
        => new { id, username, fullName = nome, type = 1, active = ativo, email = username + "@example.com", emailConfirmed = confirmado };

    private ApiFalsa Monta(bool confirma = true)
    {
        var api = new ApiFalsa()
            .Responde(HttpMethod.Get, Empresa, new { id = 2, name = "Ferragens Sul", cnpj = "11444777000161", active = true })
            .Responde(HttpMethod.Get, Admins, new[] { Admin(7, "rita", "Rita Lima"), Admin(8, "joao", "João Melo", ativo: false) })
            .Responde(HttpMethod.Post, Admins, Admin(9, "maria", "Maria Souza", confirmado: false))
            .Responde(HttpMethod.Patch, Ativa, Admin(7, "rita", "Rita Lima", ativo: false))
            .Responde(HttpMethod.Patch, "api/auth/v1/8/active", Admin(8, "joao", "João Melo"))
            .Responde(HttpMethod.Put, Senha, Admin(7, "rita", "Rita Lima"));

        var referencia = Substitute.For<IDialogReference>();
        referencia.Result.Returns(Task.FromResult<DialogResult>(confirma ? DialogResult.Ok(true) : DialogResult.Cancel()));
        _dialogo.ShowAsync<Pages.Dialog.Dialog>(default, default, default).ReturnsForAnyArgs(Task.FromResult(referencia));

        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton<ICompanyService>(new CompanyService(api.Cliente()));
        Services.AddSingleton<IAuthService>(new AuthService(api.Cliente(), new AuthStateProvider(Substitute.For<IJSRuntime>()), new SessionExpiration(), new VariablesExtensions()));
        Services.AddSingleton(new VariablesExtensions());
        Services.AddSingleton(new Dialogo(_dialogo, new SessionExpiration()));
        AddAuthorization().SetAuthorized("admingeral").SetRoles(Role.GeneralAdmin)
            .SetClaims(new Claim("unique_name", "admingeral"), new Claim(CompanyClaims.CompanyId, "1"));

        return api;
    }

    private IRenderedComponent<CompanyAdmins> Abre()
    {
        var cut = Render<CompanyAdmins>(p => p.Add(t => t.companyId, 2));
        cut.WaitForAssertion(() => Assert.Contains("Rita Lima", cut.Markup));
        return cut;
    }

    private static AngleSharp.Dom.IElement Campo(IRenderedComponent<CompanyAdmins> cut, string rotulo)
        => cut.FindAll(".mud-input-control")
              .Single(c => c.QuerySelector("label")?.TextContent.Trim() == rotulo)
              .QuerySelector("input")!;

    private static void Clica(IRenderedComponent<CompanyAdmins> cut, string texto)
        => cut.FindAll("button").Single(b => b.TextContent.Trim() == texto).Click();

    private static void Cadastra(IRenderedComponent<CompanyAdmins> cut, string email = "maria@example.com", string senha = "Senha@123",
        string confirmacao = "Senha@123")
    {
        Clica(cut, "Novo administrador");
        Campo(cut, "Nome Completo").Change("Maria Souza");
        Campo(cut, "Login").Change("maria");
        Campo(cut, "E-mail").Change(email);
        Campo(cut, "Senha").Change(senha);
        Campo(cut, "Confirmar Senha").Change(confirmacao);
        Clica(cut, "Cadastrar");
    }

    private static void RedefineSenha(IRenderedComponent<CompanyAdmins> cut, string senha = "NovaSenha@1", string confirmacao = "NovaSenha@1")
    {
        cut.Find("[aria-label='Redefinir a senha de Rita Lima']").Click();
        Campo(cut, "Nova senha").Change(senha);
        Campo(cut, "Confirmar nova senha").Change(confirmacao);
        Clica(cut, "Salvar senha");
    }

    private string UltimaMensagem()
    {
        var chamada = _dialogo.ReceivedCalls().Last(c => c.GetMethodInfo().Name == nameof(IDialogService.ShowAsync));
        return (string)((DialogParameters)chamada.GetArguments()[1]!)["ContentText"]!;
    }

    [Fact]
    public void Lista_mostra_a_empresa_e_a_situacao_de_cada_administrador()
    {
        Monta();

        var cut = Abre();

        Assert.Contains("Ferragens Sul", cut.Find(".app-toolbar").TextContent);
        var cards = cut.FindAll("article");
        Assert.Equal(2, cards.Count);
        Assert.Contains("rita@example.com", cards[0].TextContent);
        Assert.DoesNotContain("Inativo", cards[0].TextContent);
        Assert.Contains("Inativo", cards[1].TextContent);
        Assert.Single(cut.FindAll("[aria-label='Reativar João Melo']"));
    }

    [Fact]
    public void Empresa_sem_administradores_avisa_e_ainda_permite_cadastrar()
    {
        var api = Monta();
        api.Responde(HttpMethod.Get, Admins, Array.Empty<object>());

        var cut = Render<CompanyAdmins>(p => p.Add(t => t.companyId, 2));

        cut.WaitForAssertion(() => Assert.Contains("Essa empresa não tem administradores.", cut.Markup));
        Assert.Contains(cut.FindAll("button"), b => b.TextContent.Trim() == "Novo administrador");
    }

    [Fact]
    public void Erro_ao_buscar_avisa_e_volta_para_as_empresas()
    {
        var api = Monta();
        api.Responde(HttpMethod.Get, Admins, "Empresa não encontrada com o ID informado", HttpStatusCode.BadRequest);

        var cut = Render<CompanyAdmins>(p => p.Add(t => t.companyId, 2));

        cut.WaitForAssertion(() => Assert.EndsWith("/companies", Services.GetRequiredService<NavigationManager>().Uri));
        Assert.Equal("Erro ao buscar os administradores.\nEmpresa não encontrada com o ID informado", UltimaMensagem());
    }

    [Fact]
    public void Cadastro_envia_o_administrador_para_a_empresa_e_o_mostra_na_lista()
    {
        var api = Monta();
        var cut = Abre();

        Cadastra(cut);

        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll("article").Count));
        var corpo = api.JsonDe(HttpMethod.Post, Admins).RootElement;
        Assert.Equal(new[] { "email", "fullName", "password", "username" }, corpo.EnumerateObject().Select(c => c.Name).OrderBy(n => n));
        Assert.Equal("maria", corpo.GetProperty("username").GetString());
        Assert.Equal("Maria Souza", corpo.GetProperty("fullName").GetString());
        Assert.Equal("maria@example.com", corpo.GetProperty("email").GetString());
        Assert.Equal("Senha@123", corpo.GetProperty("password").GetString());

        Assert.StartsWith("Administrador cadastrado com sucesso.", UltimaMensagem());
        Assert.Contains("E-mail pendente", cut.FindAll("article").Single(a => a.TextContent.Contains("Maria Souza")).TextContent);
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Trim() == "Cadastrar");
    }

    [Fact]
    public void Recusa_do_cadastro_mostra_o_motivo_e_mantem_o_que_foi_digitado()
    {
        var api = Monta();
        api.Responde(HttpMethod.Post, Admins, "Já existe um usuário com esse nome.", HttpStatusCode.BadRequest);
        var cut = Abre();

        Cadastra(cut);

        cut.WaitForAssertion(() => Assert.Equal("Falha ao cadastrar o administrador.\nJá existe um usuário com esse nome.", UltimaMensagem()));
        Assert.Equal("maria", Campo(cut, "Login").GetAttribute("value"));
        Assert.Equal(2, cut.FindAll("article").Count);
        cut.WaitForAssertion(() => Assert.False(cut.FindAll("button").Single(b => b.TextContent.Trim() == "Cadastrar").HasAttribute("disabled")));
    }

    [Theory]
    [InlineData("maria", "Senha@123", "Senha@123", "Informe um e-mail válido.")]
    [InlineData("maria@example.com", "fraca", "fraca", PasswordPolicy.RuleMessage)]
    [InlineData("maria@example.com", "Senha@123", "Outra@123", "As senhas não conferem")]
    public void Cadastro_invalido_nao_envia_e_mostra_o_motivo(string email, string senha, string confirmacao, string motivo)
    {
        var api = Monta();
        var cut = Abre();

        Cadastra(cut, email, senha, confirmacao);

        cut.WaitForAssertion(() => Assert.Contains(cut.FindAll(".mud-input-error"), e => e.TextContent.Contains(motivo)));
        Assert.DoesNotContain(api.Requisicoes, r => r.Metodo == HttpMethod.Post);
    }

    [Fact]
    public void Desativar_confirma_envia_active_false_e_atualiza_o_card()
    {
        var api = Monta();
        var cut = Abre();

        cut.Find("[aria-label='Desativar Rita Lima']").Click();

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("[aria-label='Reativar Rita Lima']")));
        Assert.False(api.JsonDe(HttpMethod.Patch, Ativa).RootElement.GetProperty("active").GetBoolean());
        Assert.Equal("Administrador desativado com sucesso.", UltimaMensagem());
    }

    [Fact]
    public void Reativar_envia_active_true()
    {
        var api = Monta();
        var cut = Abre();

        cut.Find("[aria-label='Reativar João Melo']").Click();

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("[aria-label='Desativar João Melo']")));
        Assert.True(api.JsonDe(HttpMethod.Patch, "api/auth/v1/8/active").RootElement.GetProperty("active").GetBoolean());
    }

    [Fact]
    public void Sem_confirmar_nada_e_enviado()
    {
        var api = Monta(confirma: false);
        var cut = Abre();

        cut.Find("[aria-label='Desativar Rita Lima']").Click();

        Assert.DoesNotContain(api.Requisicoes, r => r.Metodo == HttpMethod.Patch);
    }

    [Fact]
    public void Recusa_ao_desativar_vira_aviso_e_o_card_continua_ativo()
    {
        var api = Monta();
        api.Responde(HttpMethod.Patch, Ativa, "Usuário não encontrado com o ID informado", HttpStatusCode.BadRequest);
        var cut = Abre();

        cut.Find("[aria-label='Desativar Rita Lima']").Click();

        cut.WaitForAssertion(() => Assert.Equal("Falha ao desativar o administrador.\nUsuário não encontrado com o ID informado", UltimaMensagem()));
        Assert.Single(cut.FindAll("[aria-label='Desativar Rita Lima']"));
    }

    [Fact]
    public void Redefinir_envia_so_a_senha_nova_e_fecha_o_formulario()
    {
        var api = Monta();
        var cut = Abre();

        RedefineSenha(cut);

        cut.WaitForAssertion(() => Assert.StartsWith("Senha redefinida com sucesso.", UltimaMensagem()));
        var corpo = api.JsonDe(HttpMethod.Put, Senha).RootElement;
        Assert.Equal(new[] { "newPassword" }, corpo.EnumerateObject().Select(c => c.Name));
        Assert.Equal("NovaSenha@1", corpo.GetProperty("newPassword").GetString());
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Trim() == "Salvar senha");
    }

    [Fact]
    public void Recusa_da_senha_mostra_o_motivo_e_mantem_o_formulario()
    {
        var api = Monta();
        api.Responde(HttpMethod.Put, Senha, "A nova senha precisa ser diferente da atual.", HttpStatusCode.BadRequest);
        var cut = Abre();

        RedefineSenha(cut);

        cut.WaitForAssertion(() => Assert.Equal("Falha ao redefinir a senha.\nA nova senha precisa ser diferente da atual.", UltimaMensagem()));
        Assert.Equal("NovaSenha@1", Campo(cut, "Nova senha").GetAttribute("value"));
    }

    [Theory]
    [InlineData("", "", "A nova senha é obrigatória.")]
    [InlineData("fraca", "fraca", PasswordPolicy.RuleMessage)]
    [InlineData("NovaSenha@1", "Outra@123", "As senhas não conferem")]
    public void Senha_invalida_nao_envia_e_mostra_o_motivo(string senha, string confirmacao, string motivo)
    {
        var api = Monta();
        var cut = Abre();

        RedefineSenha(cut, senha, confirmacao);

        cut.WaitForAssertion(() => Assert.Contains(cut.FindAll(".mud-input-error"), e => e.TextContent.Contains(motivo)));
        Assert.DoesNotContain(api.Requisicoes, r => r.Metodo == HttpMethod.Put);
    }

    // A senha digitada para um administrador não pode sobrar no formulário de outro.
    [Fact]
    public void Trocar_de_administrador_limpa_a_senha_digitada()
    {
        Monta();
        var cut = Abre();

        cut.Find("[aria-label='Redefinir a senha de Rita Lima']").Click();
        Campo(cut, "Nova senha").Change("NovaSenha@1");
        cut.Find("[aria-label='Redefinir a senha de João Melo']").Click();

        Assert.True(string.IsNullOrEmpty(Campo(cut, "Nova senha").GetAttribute("value")));
    }

    [Fact]
    public void Tela_so_abre_para_o_administrador_geral()
    {
        Assert.Equal(Role.GeneralAdmin, typeof(CompanyAdmins).GetCustomAttribute<AuthorizeAttribute>()?.Roles);
    }
}
