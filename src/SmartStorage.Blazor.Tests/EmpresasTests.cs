using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Claims;
using Bunit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using SmartStorage.Blazor.Authentication;
using SmartStorage.Blazor.Layout;
using SmartStorage.Blazor.Pages.Company;
using SmartStorage.Blazor.Services;
using SmartStorage.Blazor.Services.IServices;
using SmartStorage.Blazor.Utils.Globalization;
using SmartStorage.Blazor.Utils.Variables;
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.Validation;
using Dialogo = SmartStorage.Blazor.Utils.ShowDialog.ShowDialog;

namespace SmartStorage.Blazor.Tests;

/// <summary>
/// Telas de empresas do administrador geral (RF-35): lista, cadastro com o primeiro
/// administrador, edição, ativar e desativar, e o menu escondido para os outros papéis.
/// </summary>
public class EmpresasTests : BunitContext, IAsyncLifetime
{
    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    private const string Empresas = "api/companies/v1";

    private readonly IDialogService _dialogo = Substitute.For<IDialogService>();

    private static object Empresa(int id, string nome, string cnpj, bool ativa = true)
        => new { id, name = nome, cnpj, dateRegister = "2026-12-08T13:30:00", active = ativa };

    private ApiFalsa Monta(bool confirma = true, string papel = Role.GeneralAdmin)
    {
        var api = new ApiFalsa()
            .Responde(HttpMethod.Get, Empresas, new[]
            {
                Empresa(1, "SmartStorage", "11222333000181"),
                Empresa(2, "Ferragens Sul", "11444777000161"),
                Empresa(3, "Casa Antiga", "12ABC34501DE35", ativa: false),
            })
            .Responde(HttpMethod.Get, $"{Empresas}/2", Empresa(2, "Ferragens Sul", "11444777000161"))
            .Responde(HttpMethod.Post, Empresas, Empresa(4, "Nova", "11444777000161"))
            .Responde(HttpMethod.Put, $"{Empresas}/2", Empresa(2, "Ferragens Norte", "12ABC34501DE35"))
            .Responde(HttpMethod.Patch, $"{Empresas}/2/active", Empresa(2, "Ferragens Sul", "11444777000161", ativa: false))
            .Responde(HttpMethod.Patch, $"{Empresas}/3/active", Empresa(3, "Casa Antiga", "12ABC34501DE35"));

        var referencia = Substitute.For<IDialogReference>();
        referencia.Result.Returns(Task.FromResult<DialogResult>(confirma ? DialogResult.Ok(true) : DialogResult.Cancel()));
        _dialogo.ShowAsync<Pages.Dialog.Dialog>(default, default, default).ReturnsForAnyArgs(Task.FromResult(referencia));

        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton<ICompanyService>(new CompanyService(api.Cliente()));
        Services.AddSingleton(new VariablesExtensions());
        Services.AddSingleton(new Dialogo(_dialogo, new SessionExpiration()));
        AddAuthorization().SetAuthorized("admingeral").SetRoles(papel)
            .SetClaims(new Claim("unique_name", "admingeral"), new Claim(CompanyClaims.CompanyId, "1"));

        return api;
    }

    // As dicas dos botões da tabela exigem o MudPopoverProvider, como irmão da tela.
    private IRenderedComponent<IComponent> Abre<T>(Action<IDictionary<string, object>> parametros = null) where T : IComponent
    {
        var valores = new Dictionary<string, object>();
        parametros?.Invoke(valores);

        return Render(builder =>
        {
            builder.OpenComponent<MudPopoverProvider>(0);
            builder.CloseComponent();

            builder.OpenComponent<T>(1);
            builder.AddMultipleAttributes(2, valores);
            builder.CloseComponent();
        });
    }

    private IRenderedComponent<IComponent> AbreLista()
    {
        var cut = Abre<Companies>();
        cut.WaitForAssertion(() => Assert.Contains("Ferragens Sul", cut.Markup));
        return cut;
    }

    private IRenderedComponent<IComponent> AbreEdicao()
    {
        var cut = Abre<EditCompany>(p => p["companyId"] = 2);
        cut.WaitForAssertion(() => Assert.Equal("Ferragens Sul", Campo(cut, "Nome da empresa").GetAttribute("value")));
        return cut;
    }

    private static AngleSharp.Dom.IElement Campo(IRenderedComponent<IComponent> cut, string rotulo)
        => cut.FindAll(".mud-input-control")
              .Single(c => c.QuerySelector("label")?.TextContent.Trim() == rotulo)
              .QuerySelector("input")!;

    private static void Clica(IRenderedComponent<IComponent> cut, string texto)
        => cut.FindAll("button").Single(b => b.TextContent.Trim() == texto).Click();

    private static void Cadastra(IRenderedComponent<IComponent> cut, string nome = "Nova", string cnpj = "11.444.777/0001-61",
        string senha = "Senha@123", string confirmacao = "Senha@123", string email = "maria@example.com")
    {
        Campo(cut, "Nome da empresa").Change(nome);
        Campo(cut, "CNPJ").Change(cnpj);
        Campo(cut, "Nome Completo").Change("Maria Souza");
        Campo(cut, "Login").Change("maria");
        Campo(cut, "E-mail").Change(email);
        Campo(cut, "Senha").Change(senha);
        Campo(cut, "Confirmar Senha").Change(confirmacao);
        Clica(cut, "Cadastrar");
    }

    private DialogParameters UltimoDialogo()
        => (DialogParameters)_dialogo.ReceivedCalls().Last(c => c.GetMethodInfo().Name == nameof(IDialogService.ShowAsync)).GetArguments()[1]!;

    private string UltimaMensagem() => (string)UltimoDialogo()["ContentText"]!;

    [Fact]
    public void Lista_mostra_nome_cnpj_formatado_situacao_e_cadastro()
    {
        Monta();

        var cut = AbreLista();

        var linhas = cut.FindAll("tbody tr").Select(l => l.TextContent).ToList();
        Assert.Equal(3, linhas.Count);
        Assert.Contains("11.444.777/0001-61", linhas[1]);
        Assert.Contains("08/12/2026", linhas[1]);
        Assert.Contains("Ativa", linhas[1]);
        Assert.Contains("12.ABC.345/01DE-35", linhas[2]);
        Assert.Contains("Inativa", linhas[2]);
    }

    [Fact]
    public void Erro_ao_listar_vira_aviso()
    {
        var api = Monta();
        api.Responde(HttpMethod.Get, Empresas, "Erro inesperado. Tente novamente.", HttpStatusCode.InternalServerError);

        var cut = Abre<Companies>();

        cut.WaitForAssertion(() => Assert.Equal("Erro ao buscar as empresas.\nErro inesperado. Tente novamente.", UltimaMensagem()));
    }

    [Fact]
    public void Propria_empresa_nao_tem_o_botao_de_desativar()
    {
        Monta();

        var cut = AbreLista();

        Assert.Empty(cut.FindAll("[aria-label='Desativar SmartStorage']"));
        Assert.Single(cut.FindAll("[aria-label='Editar SmartStorage']"));
        Assert.Single(cut.FindAll("[aria-label='Desativar Ferragens Sul']"));
        Assert.Single(cut.FindAll("[aria-label='Reativar Casa Antiga']"));
    }

    [Fact]
    public void Cada_empresa_leva_aos_administradores_dela()
    {
        Monta();

        var cut = AbreLista();

        Assert.Equal("companies/2/admins", cut.Find("[aria-label='Administradores de Ferragens Sul']").GetAttribute("href"));
        Assert.Single(cut.FindAll("[aria-label='Administradores de SmartStorage']"));
    }

    [Fact]
    public void Desativar_confirma_envia_active_false_e_atualiza_a_linha()
    {
        var api = Monta();
        var cut = AbreLista();

        cut.Find("[aria-label='Desativar Ferragens Sul']").Click();

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("[aria-label='Reativar Ferragens Sul']")));
        Assert.False(api.JsonDe(HttpMethod.Patch, $"{Empresas}/2/active").RootElement.GetProperty("active").GetBoolean());
        Assert.Equal("Empresa desativada com sucesso.", UltimaMensagem());
    }

    [Fact]
    public void Reativar_envia_active_true()
    {
        var api = Monta();
        var cut = AbreLista();

        cut.Find("[aria-label='Reativar Casa Antiga']").Click();

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("[aria-label='Desativar Casa Antiga']")));
        Assert.True(api.JsonDe(HttpMethod.Patch, $"{Empresas}/3/active").RootElement.GetProperty("active").GetBoolean());
    }

    [Fact]
    public void Sem_confirmar_nada_e_enviado()
    {
        var api = Monta(confirma: false);
        var cut = AbreLista();

        cut.Find("[aria-label='Desativar Ferragens Sul']").Click();

        Assert.DoesNotContain(api.Requisicoes, r => r.Metodo == HttpMethod.Patch);
    }

    [Fact]
    public void Recusa_ao_desativar_vira_aviso_e_a_linha_continua_ativa()
    {
        var api = Monta();
        api.Responde(HttpMethod.Patch, $"{Empresas}/2/active", "Empresa não encontrada com o ID informado", HttpStatusCode.BadRequest);
        var cut = AbreLista();

        cut.Find("[aria-label='Desativar Ferragens Sul']").Click();

        cut.WaitForAssertion(() => Assert.Equal("Falha ao desativar a empresa.\nEmpresa não encontrada com o ID informado", UltimaMensagem()));
        Assert.Single(cut.FindAll("[aria-label='Desativar Ferragens Sul']"));
    }

    [Fact]
    public void Cadastro_envia_a_empresa_com_o_administrador_e_o_cnpj_sem_pontuacao()
    {
        var api = Monta();
        var cut = Abre<CreateCompany>();

        Cadastra(cut, cnpj: "12.abc.345/01de-35");

        cut.WaitForAssertion(() => Assert.Contains(api.Requisicoes, r => r.Metodo == HttpMethod.Post));
        var corpo = api.JsonDe(HttpMethod.Post, Empresas).RootElement;
        Assert.Equal(new[] { "admin", "cnpj", "name" }, corpo.EnumerateObject().Select(c => c.Name).OrderBy(n => n));
        Assert.Equal("Nova", corpo.GetProperty("name").GetString());
        Assert.Equal("12ABC34501DE35", corpo.GetProperty("cnpj").GetString());

        var admin = corpo.GetProperty("admin");
        Assert.Equal(new[] { "email", "fullName", "password", "username" }, admin.EnumerateObject().Select(c => c.Name).OrderBy(n => n));
        Assert.Equal("maria@example.com", admin.GetProperty("email").GetString());
        Assert.Equal("maria", admin.GetProperty("username").GetString());
        Assert.Equal("Maria Souza", admin.GetProperty("fullName").GetString());
        Assert.Equal("Senha@123", admin.GetProperty("password").GetString());

        cut.WaitForAssertion(() => Assert.Equal("Empresa cadastrada com sucesso.", UltimaMensagem()));
        Assert.Equal("companies", (string)UltimoDialogo()["Navigate"]!);
    }

    [Fact]
    public void Recusa_do_cadastro_mostra_o_motivo_e_mantem_o_que_foi_digitado()
    {
        var api = Monta();
        api.Responde(HttpMethod.Post, Empresas, "Já existe uma empresa com esse CNPJ.", HttpStatusCode.BadRequest);
        var cut = Abre<CreateCompany>();

        Cadastra(cut);

        cut.WaitForAssertion(() => Assert.Equal("Falha ao cadastrar a empresa.\nJá existe uma empresa com esse CNPJ.", UltimaMensagem()));
        Assert.Equal("Nova", Campo(cut, "Nome da empresa").GetAttribute("value"));
        Assert.Equal("maria", Campo(cut, "Login").GetAttribute("value"));
        Assert.False(cut.FindAll("button").Single(b => b.TextContent.Trim() == "Cadastrar").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("  ", "11444777000161", "Senha@123", "Senha@123", "O nome da empresa é obrigatório.")]
    [InlineData("Nova", "", "Senha@123", "Senha@123", "O CNPJ da empresa é obrigatório.")]
    [InlineData("Nova", "11444777000162", "Senha@123", "Senha@123", "CNPJ inválido.")]
    [InlineData("Nova", "11444777000161", "", "", "A senha é obrigatória!")]
    [InlineData("Nova", "11444777000161", "fraca", "fraca", PasswordPolicy.RuleMessage)]
    [InlineData("Nova", "11444777000161", "Senha@123", "Outra@123", "As senhas não conferem")]
    public void Cadastro_invalido_nao_envia_e_mostra_o_motivo(string nome, string cnpj, string senha, string confirmacao, string motivo)
    {
        var api = Monta();
        var cut = Abre<CreateCompany>();

        Cadastra(cut, nome, cnpj, senha, confirmacao);

        cut.WaitForAssertion(() => Assert.Contains(cut.FindAll(".mud-input-error"), e => e.TextContent.Contains(motivo)));
        Assert.Empty(api.Requisicoes);
    }

    [Fact]
    public void E_mail_invalido_do_administrador_nao_envia_e_mostra_o_motivo()
    {
        var api = Monta();
        var cut = Abre<CreateCompany>();

        Cadastra(cut, email: "maria");

        cut.WaitForAssertion(() => Assert.Contains(cut.FindAll(".mud-input-error"), e => e.TextContent.Contains("Informe um e-mail válido.")));
        Assert.Empty(api.Requisicoes);
    }

    [Fact]
    public void Cadastro_vazio_cobra_tambem_o_administrador()
    {
        var api = Monta();
        var cut = Abre<CreateCompany>();

        Clica(cut, "Cadastrar");

        cut.WaitForAssertion(() => Assert.Contains("Informe o usuário do administrador.", cut.Markup));
        Assert.Contains("Informe o nome completo do administrador.", cut.Markup);
        Assert.Contains("O e-mail é obrigatório.", cut.Markup);
        Assert.Empty(api.Requisicoes);
    }

    [Fact]
    public void Edicao_carrega_a_empresa_e_envia_so_nome_e_cnpj()
    {
        var api = Monta();
        var cut = AbreEdicao();

        Assert.Equal("11.444.777/0001-61", Campo(cut, "CNPJ").GetAttribute("value"));
        Assert.DoesNotContain("Primeiro administrador", cut.Markup);

        Campo(cut, "Nome da empresa").Change("Ferragens Norte");
        Clica(cut, "Atualizar");

        cut.WaitForAssertion(() => Assert.Contains(api.Requisicoes, r => r.Metodo == HttpMethod.Put));
        var corpo = api.JsonDe(HttpMethod.Put, $"{Empresas}/2").RootElement;
        Assert.Equal(new[] { "cnpj", "name" }, corpo.EnumerateObject().Select(c => c.Name).OrderBy(n => n));
        Assert.Equal("Ferragens Norte", corpo.GetProperty("name").GetString());
        Assert.Equal("11444777000161", corpo.GetProperty("cnpj").GetString());
        cut.WaitForAssertion(() => Assert.Equal("Empresa atualizada com sucesso.", UltimaMensagem()));
    }

    [Fact]
    public void Recusa_da_edicao_mostra_o_motivo()
    {
        var api = Monta();
        api.Responde(HttpMethod.Put, $"{Empresas}/2", "Já existe uma empresa com esse CNPJ.", HttpStatusCode.BadRequest);
        var cut = AbreEdicao();

        Clica(cut, "Atualizar");

        cut.WaitForAssertion(() => Assert.Equal("Falha ao atualizar a empresa.\nJá existe uma empresa com esse CNPJ.", UltimaMensagem()));
    }

    [Fact]
    public void Empresa_inexistente_avisa_e_volta_para_a_lista()
    {
        var api = Monta();
        api.Responde(HttpMethod.Get, $"{Empresas}/99", "Empresa não encontrada com o ID informado", HttpStatusCode.BadRequest);

        var cut = Abre<EditCompany>(p => p["companyId"] = 99);

        cut.WaitForAssertion(() => Assert.EndsWith("/companies", Services.GetRequiredService<NavigationManager>().Uri));
        Assert.Contains("Empresa não encontrada com o ID informado", UltimaMensagem());
    }

    [Theory]
    [InlineData(Role.GeneralAdmin, true)]
    [InlineData(Role.Admin, false)]
    [InlineData(Role.Client, false)]
    public void Menu_empresas_so_aparece_para_o_administrador_geral(string papel, bool aparece)
    {
        Monta(papel: papel);

        var cut = Abre<NavMenu>();

        Assert.Contains("Produtos em estoque", cut.Markup);
        Assert.Equal(aparece, cut.FindAll("a[href='companies']").Any());
    }

    [Theory]
    [InlineData(typeof(Companies))]
    [InlineData(typeof(CreateCompany))]
    [InlineData(typeof(EditCompany))]
    public void Telas_so_abrem_para_o_administrador_geral(Type tela)
    {
        Assert.Equal(Role.GeneralAdmin, tela.GetCustomAttribute<AuthorizeAttribute>()?.Roles);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData(" 11.444.777/0001-61 ", "11444777000161")]
    [InlineData("12abc34501de35", "12ABC34501DE35")]
    public void Cnpj_vai_para_a_api_sem_pontuacao_e_em_maiusculas(string digitado, string enviado)
    {
        Assert.Equal(enviado, CnpjText.Normalize(digitado));
    }
}
