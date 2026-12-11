using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SmartStorage.AuthenticationAPI.Contract;
using SmartStorage.MessageBus;
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.Enum;
using SmartStorage_Shared.Model;
using SmartStorage_Shared.VO;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// O cadastro de empresas é só do administrador geral (RF-35). A empresa nasce com o primeiro
/// administrador e o colaborador padrão, tudo ou nada, e nunca é excluída, só desativada (RN-33).
/// </summary>
public class EmpresasTests : IDisposable
{
    private const string Rota = "/api/companies/v1";
    private const string CnpjLivre = "11444777000161";
    private const string CnpjUsado = "11222333000181";

    // Uma API por teste, e não IClassFixture: as empresas falsas mudam de estado em cada um.
    private readonly ApiEmMemoria _api = new();

    private readonly Company _doGeral = new() { ComId = 1, ComName = "SmartStorage", ComCnpj = CnpjUsado };

    private readonly Company _outra = new() { ComId = 2, ComName = "Outra", ComCnpj = "22233344000183" };

    public EmpresasTests()
    {
        _api.Empresas.FindAllCompanies().Returns([_doGeral, _outra]);
        _api.Empresas.FindCompanyById(1).Returns(_doGeral);
        _api.Empresas.FindCompanyById(2).Returns(_outra);
        _api.Empresas.FindCompanyById(99).Returns((Company)null);
        _api.Empresas.CnpjInUse(CnpjUsado, Arg.Any<int?>()).Returns(true);
        _api.Empresas.UpdateCompany(Arg.Any<Company>()).Returns(c => c.Arg<Company>());
        _api.Empresas.CreateNewCompany(Arg.Any<Company>(), Arg.Any<User>(), Arg.Any<Employee>()).Returns(c =>
        {
            c.Arg<Company>().ComId = 3;
            return c.Arg<Company>();
        });
        _api.Empresas.ClearReceivedCalls();

        _api.Usuarios.FindByUsername(Arg.Any<string>()).Returns((User)null);
        _api.Usuarios.FindByUsername("admin").Returns(new User { Id = 1, Username = "admin" });
    }

    public void Dispose() => _api.Dispose();

    private HttpClient Cliente(string papel = Role.GeneralAdmin)
    {
        using var escopo = _api.Services.CreateScope();
        var token = escopo.ServiceProvider.GetRequiredService<ITokenGenerator>().GenerateAccessToken(
        [
            new Claim(JwtRegisteredClaimNames.UniqueName, "admingeral"),
            new Claim(ClaimTypes.Role, papel),
            new Claim(CompanyClaims.CompanyId, "1")
        ]);

        var cliente = _api.CreateClient();
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return cliente;
    }

    private static object Corpo(string nome = "Empresa Nova", string cnpj = CnpjLivre, string username = "maria",
        string fullName = "Maria Souza", string senha = "Senha@123", string email = "maria@example.com")
        => new { name = nome, cnpj, admin = new { username, fullName, password = senha, email } };

    private static async Task Recusa(HttpResponseMessage resposta, string mensagem)
    {
        Assert.Equal(mensagem, await resposta.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
    }

    private void NadaGravado()
    {
        _api.Empresas.DidNotReceiveWithAnyArgs().CreateNewCompany(default, default, default);
        _api.Empresas.DidNotReceiveWithAnyArgs().UpdateCompany(default);
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("GET", "/2")]
    [InlineData("POST", "")]
    [InlineData("PUT", "/2")]
    [InlineData("PATCH", "/2/active")]
    public async Task So_o_administrador_geral_acessa(string metodo, string caminho)
    {
        HttpRequestMessage Pedido() => new(new HttpMethod(metodo), Rota + caminho)
        {
            Content = metodo == "GET" ? null : JsonContent.Create(new { name = "X", cnpj = CnpjLivre, active = false })
        };

        using var anonimo = _api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.SendAsync(Pedido())).StatusCode);

        foreach (var papel in new[] { Role.Admin, Role.Client })
        {
            using var cliente = Cliente(papel);
            Assert.Equal(HttpStatusCode.Forbidden, (await cliente.SendAsync(Pedido())).StatusCode);
        }

        Assert.Empty(_api.Empresas.ReceivedCalls());
    }

    [Fact]
    public async Task Lista_e_busca_trazem_os_dados_da_empresa()
    {
        _outra.ComActive = false;
        using var cliente = Cliente();

        var lista = await cliente.GetFromJsonAsync<JsonElement>(Rota);
        Assert.Equal([1, 2], lista.EnumerateArray().Select(e => e.GetProperty("id").GetInt32()));

        var empresa = await cliente.GetFromJsonAsync<JsonElement>(Rota + "/2");
        Assert.Equal("Outra", empresa.GetProperty("name").GetString());
        Assert.Equal("22233344000183", empresa.GetProperty("cnpj").GetString());
        Assert.False(empresa.GetProperty("active").GetBoolean());
    }

    [Fact]
    public async Task Cadastro_cria_a_empresa_com_o_administrador_e_o_colaborador_padrao()
    {
        using var cliente = Cliente();

        var resposta = await cliente.PostAsJsonAsync(Rota, Corpo(nome: "  Empresa Nova "));
        var json = await resposta.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal(3, JsonDocument.Parse(json).RootElement.GetProperty("id").GetInt32());
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);

        _api.Empresas.Received(1).CreateNewCompany(
            Arg.Is<Company>(c => c.ComName == "Empresa Nova" && c.ComCnpj == CnpjLivre && c.ComActive),
            Arg.Is<User>(u => u.Username == "maria" && u.FullName == "Maria Souza"
                && u.UseType == TipoUsuario.Administrador && u.UseActive && u.Password.Length > 0 && u.Password != "Senha@123"),
            Arg.Is<Employee>(e => e.EmpName == Employee.DefaultEmployeeName && e.EmpCpf.Length == 11 && e.EmpRg.Length > 0));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("11444777000162")]
    [InlineData("11.444.777/0001-61")]
    public async Task Cnpj_invalido_e_recusado_no_cadastro_e_na_edicao(string cnpj)
    {
        using var cliente = Cliente();

        await Recusa(await cliente.PostAsJsonAsync(Rota, Corpo(cnpj: cnpj)), "CNPJ inválido.");
        await Recusa(await cliente.PutAsJsonAsync(Rota + "/2", new { name = "Outra", cnpj }), "CNPJ inválido.");
        NadaGravado();
    }

    [Fact]
    public async Task Cnpj_repetido_e_recusado_no_cadastro_e_na_edicao()
    {
        using var cliente = Cliente();

        await Recusa(await cliente.PostAsJsonAsync(Rota, Corpo(cnpj: CnpjUsado)), "Já existe uma empresa com esse CNPJ.");
        await Recusa(await cliente.PutAsJsonAsync(Rota + "/2", new { name = "Outra", cnpj = CnpjUsado }), "Já existe uma empresa com esse CNPJ.");
        NadaGravado();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Nome_vazio_e_recusado_no_cadastro_e_na_edicao(string nome)
    {
        using var cliente = Cliente();

        await Recusa(await cliente.PostAsJsonAsync(Rota, Corpo(nome: nome)), "O nome da empresa é obrigatório.");
        await Recusa(await cliente.PutAsJsonAsync(Rota + "/2", new { name = nome, cnpj = CnpjLivre }), "O nome da empresa é obrigatório.");
        NadaGravado();
    }

    [Fact]
    public async Task Nome_vai_de_1_a_120_caracteres()
    {
        using var cliente = Cliente();

        await Recusa(await cliente.PostAsJsonAsync(Rota, Corpo(nome: new string('a', 121))), "Insira no máximo 120 caracteres.");
        NadaGravado();

        foreach (var nome in new[] { "X", new string('a', 120) })
            Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsJsonAsync(Rota, Corpo(nome: nome))).StatusCode);
    }

    public static TheoryData<string, string, string, string> AdministradoresInvalidos => new()
    {
        { "", "Maria Souza", "Senha@123", "Informe o usuário do administrador." },
        { new string('u', 51), "Maria Souza", "Senha@123", "Insira no máximo 50 caracteres." },
        { "maria", " ", "Senha@123", "Informe o nome completo do administrador." },
        { "maria", new string('n', 121), "Senha@123", "Insira no máximo 120 caracteres." },
        { "maria", "Maria Souza", "fraca", "A senha precisa ter ao menos 8 caracteres, com uma letra, um número e um caractere especial." },
        { "admin", "Maria Souza", "Senha@123", "Já existe um usuário com esse nome." }
    };

    [Theory]
    [MemberData(nameof(AdministradoresInvalidos))]
    public async Task Administrador_invalido_nao_grava_a_empresa(string username, string fullName, string senha, string mensagem)
    {
        using var cliente = Cliente();

        await Recusa(await cliente.PostAsJsonAsync(Rota, Corpo(username: username, fullName: fullName, senha: senha)), mensagem);
        NadaGravado();
    }

    [Theory]
    [InlineData(null, "O e-mail é obrigatório.")]
    [InlineData("maria", "Informe um e-mail válido.")]
    public async Task Administrador_sem_e_mail_valido_nao_grava_a_empresa(string email, string mensagem)
    {
        using var cliente = Cliente();

        await Recusa(await cliente.PostAsJsonAsync(Rota, Corpo(email: email)), mensagem);
        NadaGravado();
        _api.Fila.DidNotReceiveWithAnyArgs().SendMessage(default, default);
    }

    [Fact]
    public async Task Administrador_da_empresa_nova_recebe_o_link_de_confirmacao()
    {
        _api.Empresas.CreateNewCompany(Arg.Any<Company>(), Arg.Any<User>(), Arg.Any<Employee>()).Returns(c =>
        {
            c.Arg<User>().Id = 30;
            return c.Arg<Company>();
        });
        using var cliente = Cliente();

        Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsJsonAsync(Rota, Corpo(email: " maria@example.com "))).StatusCode);

        _api.Empresas.Received(1).CreateNewCompany(Arg.Any<Company>(),
            Arg.Is<User>(u => u.UseEmail == "maria@example.com" && !u.UseEmailConfirmed), Arg.Any<Employee>());
        _api.Tokens.Received(1).CreateNewUserToken(Arg.Is<UserToken>(t => t.UtkUseId == 30 && t.UtkType == TipoTokenUsuario.ConfirmacaoEmail));
        _api.Fila.Received(1).SendMessage(
            Arg.Is<BaseMessage>(m => m is EmailConfirmationVO && ((EmailConfirmationVO)m).Email == "maria@example.com"),
            EmailConfirmationVO.QueueName);
    }

    [Fact]
    public async Task Cadastro_sem_administrador_nao_grava_a_empresa()
    {
        using var cliente = Cliente();

        await Recusa(await cliente.PostAsJsonAsync(Rota, new { name = "Empresa Nova", cnpj = CnpjLivre }), "Informe o usuário do administrador.");
        NadaGravado();
    }

    [Theory]
    [InlineData("UQ_Company_cnpj", "Já existe uma empresa com esse CNPJ.")]
    [InlineData("UQ_users_user_name", "Já existe um usuário com esse nome.")]
    [InlineData("UQ_User_email", "Já existe um usuário com esse e-mail.")]
    public async Task Indice_unico_violado_na_corrida_vira_recusa_de_regra(string indice, string mensagem)
    {
        _api.Empresas.CreateNewCompany(Arg.Any<Company>(), Arg.Any<User>(), Arg.Any<Employee>()).Throws(new DbUpdateException("Erro ao salvar.",
            new Exception($"Cannot insert duplicate key row with unique index '{indice}'.")));
        using var cliente = Cliente();

        await Recusa(await cliente.PostAsJsonAsync(Rota, Corpo()), mensagem);
    }

    [Fact]
    public async Task Edicao_muda_so_nome_e_cnpj_e_nao_conta_o_proprio_cnpj_como_repetido()
    {
        using var cliente = Cliente();

        var resposta = await cliente.PutAsJsonAsync(Rota + "/2", new { name = "Renomeada", cnpj = CnpjLivre, active = false, id = 9 });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal((2, "Renomeada", CnpjLivre, true), (_outra.ComId, _outra.ComName, _outra.ComCnpj, _outra.ComActive));
        _api.Empresas.Received(1).CnpjInUse(CnpjLivre, 2);
        _api.Empresas.Received(1).UpdateCompany(_outra);
    }

    [Fact]
    public async Task Desativar_e_reativar_outra_empresa()
    {
        using var cliente = Cliente();

        Assert.Equal(HttpStatusCode.OK, (await cliente.PatchAsJsonAsync(Rota + "/2/active", new { active = false })).StatusCode);
        Assert.False(_outra.ComActive);

        Assert.Equal(HttpStatusCode.OK, (await cliente.PatchAsJsonAsync(Rota + "/2/active", new { active = true })).StatusCode);
        Assert.True(_outra.ComActive);
        _api.Empresas.Received(2).UpdateCompany(_outra);
    }

    [Fact]
    public async Task Empresa_do_administrador_geral_nao_e_desativada()
    {
        using var cliente = Cliente();

        await Recusa(await cliente.PatchAsJsonAsync(Rota + "/1/active", new { active = false }),
            "A empresa do administrador geral não pode ser desativada.");
        Assert.True(_doGeral.ComActive);
        NadaGravado();
    }

    [Fact]
    public async Task Situacao_sem_o_campo_active_e_recusada()
    {
        using var cliente = Cliente();

        await Recusa(await cliente.PatchAsJsonAsync(Rota + "/2/active", new { }), "Informe se a empresa fica ativa.");
        Assert.True(_outra.ComActive);
        NadaGravado();
    }

    [Fact]
    public async Task Empresa_inexistente_e_recusada_na_busca_na_edicao_e_na_situacao()
    {
        const string mensagem = "Empresa não encontrada com o ID informado";
        using var cliente = Cliente();

        await Recusa(await cliente.GetAsync(Rota + "/99"), mensagem);
        await Recusa(await cliente.PutAsJsonAsync(Rota + "/99", new { name = "X", cnpj = CnpjLivre }), mensagem);
        await Recusa(await cliente.PatchAsJsonAsync(Rota + "/99/active", new { active = false }), mensagem);
        NadaGravado();
    }
}
