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
using SmartStorage.AuthenticationAPI.Repositories.Implementations;
using SmartStorage.MessageBus;
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.Enum;
using SmartStorage_API.Model.Context;
using SmartStorage_Shared.Model;
using SmartStorage_Shared.VO;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// O administrador geral lista e cadastra os administradores de qualquer empresa, sem ver os demais
/// usuários dela (RF-49, D-41).
/// </summary>
public class AdministradoresDaEmpresaTests : IDisposable
{
    private const string Rota = "/api/companies/v1/2/admins";
    private const string EmpresaInexistente = "/api/companies/v1/99/admins";

    private readonly ApiEmMemoria _api = new();

    public AdministradoresDaEmpresaTests()
    {
        _api.Empresas.FindCompanyById(2).Returns(new Company { ComId = 2, ComName = "Outra" });
        _api.Empresas.FindCompanyById(99).Returns((Company)null);

        _api.Usuarios.FindByUsername(Arg.Any<string>()).Returns((User)null);
        _api.Usuarios.FindByUsername("admin").Returns(new User { Id = 1, Username = "admin" });
        _api.Usuarios.Create(Arg.Any<User>()).Returns(c =>
        {
            c.Arg<User>().Id = 30;
            return c.Arg<User>();
        });
        _api.Usuarios.ClearReceivedCalls();
        _api.Empresas.ClearReceivedCalls();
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

    private static object Corpo(string username = "maria", string fullName = "Maria Souza", string password = "Senha@123",
        string email = "maria@example.com")
        => new { username, fullName, password, email };

    private static async Task Recusa(HttpResponseMessage resposta, string mensagem)
    {
        Assert.Equal(mensagem, await resposta.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
    }

    private void NadaGravado()
    {
        _api.Usuarios.DidNotReceiveWithAnyArgs().Create(default);
        _api.Fila.DidNotReceiveWithAnyArgs().SendMessage(default, default);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public async Task So_o_administrador_geral_acessa(string metodo)
    {
        HttpRequestMessage Pedido() => new(new HttpMethod(metodo), Rota)
        {
            Content = metodo == "GET" ? null : JsonContent.Create(Corpo())
        };

        using var anonimo = _api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.SendAsync(Pedido())).StatusCode);

        foreach (var papel in new[] { Role.Admin, Role.Client })
        {
            using var cliente = Cliente(papel);
            Assert.Equal(HttpStatusCode.Forbidden, (await cliente.SendAsync(Pedido())).StatusCode);
        }

        Assert.Empty(_api.Empresas.ReceivedCalls());
        NadaGravado();
    }

    [Fact]
    public void A_consulta_so_alcanca_os_administradores_da_empresa_pedida()
    {
        var usuarios = new[]
        {
            new User { Username = "rita", UseComId = 2, UseType = TipoUsuario.Administrador },
            new User { Username = "operador", UseComId = 2, UseType = TipoUsuario.Usuario },
            new User { Username = "geral", UseComId = 2, UseType = TipoUsuario.AdministradorGeral },
            new User { Username = "ana", UseComId = 2, UseType = TipoUsuario.Administrador, UseActive = false },
            new User { Username = "admin", UseComId = 1, UseType = TipoUsuario.Administrador }
        };

        // O inativo aparece, porque é pela lista que ele será reativado.
        Assert.Equal(["ana", "rita"], UserRepository.CompanyAdmins(usuarios.AsQueryable(), 2).Select(u => u.Username));
    }

    private sealed class EmpresaDoGeral : ICompanyContext
    {
        public int? CompanyId => 1;
    }

    // Só o SQL montado pelo EF, sem banco: o filtro da empresa do token esconderia as outras.
    [Fact]
    public void A_consulta_nao_fica_presa_na_empresa_do_administrador_geral()
    {
        using var contexto = new SmartStorageContext(
            new DbContextOptionsBuilder<SmartStorageContext>().UseSqlServer("Server=nenhum;Database=nenhum").Options,
            new EmpresaDoGeral());

        var sql = UserRepository.CompanyAdmins(contexto.Users, 2).ToQueryString();
        var filtro = sql[sql.IndexOf("WHERE", StringComparison.Ordinal)..];

        Assert.Contains("= 2;", sql);
        Assert.DoesNotContain("= 1;", sql);
        Assert.Contains("[UseComId] = ", filtro);
        Assert.Contains("[UseType] = ", filtro);
    }

    [Fact]
    public async Task Lista_traz_a_conta_dos_administradores_sem_a_senha()
    {
        _api.Usuarios.FindCompanyAdmins(2).Returns(
        [
            new User { Id = 7, Username = "rita", FullName = "Rita Lima", UseType = TipoUsuario.Administrador, Password = "hash-secreto",
                RefreshToken = "refresh-secreto", UseEmail = "rita@example.com", UseEmailConfirmed = true }
        ]);
        using var cliente = Cliente();

        var json = await cliente.GetStringAsync(Rota);

        var admin = Assert.Single(JsonDocument.Parse(json).RootElement.EnumerateArray());
        Assert.Equal(7, admin.GetProperty("id").GetInt64());
        Assert.Equal("rita", admin.GetProperty("username").GetString());
        Assert.Equal("rita@example.com", admin.GetProperty("email").GetString());
        Assert.True(admin.GetProperty("active").GetBoolean());
        Assert.DoesNotContain("secreto", json);
    }

    [Fact]
    public async Task Cadastro_cria_o_administrador_na_empresa_pedida_e_envia_o_link()
    {
        using var cliente = Cliente();

        var resposta = await cliente.PostAsJsonAsync(Rota, Corpo(email: " maria@example.com "));
        var json = await resposta.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal(30, JsonDocument.Parse(json).RootElement.GetProperty("id").GetInt64());
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);

        _api.Usuarios.Received(1).Create(Arg.Is<User>(u => u.UseComId == 2 && u.UseType == TipoUsuario.Administrador
            && u.Username == "maria" && u.FullName == "Maria Souza" && u.UseActive
            && u.UseEmail == "maria@example.com" && !u.UseEmailConfirmed
            && u.Password.Length > 0 && u.Password != "Senha@123"));
        _api.Fila.Received(1).SendMessage(
            Arg.Is<BaseMessage>(m => m is EmailConfirmationVO && ((EmailConfirmationVO)m).Email == "maria@example.com"),
            EmailConfirmationVO.QueueName);
    }

    // Empresa e tipo não são do corpo: quem os manda não escolhe nem um nem outro (RN-32).
    [Fact]
    public async Task Empresa_e_tipo_no_corpo_sao_ignorados()
    {
        using var cliente = Cliente();

        var resposta = await cliente.PostAsJsonAsync(Rota, new
        {
            username = "maria", fullName = "Maria Souza", password = "Senha@123", email = "maria@example.com",
            type = 2, useType = 2, companyId = 1, useComId = 1
        });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        _api.Usuarios.Received(1).Create(Arg.Is<User>(u => u.UseComId == 2 && u.UseType == TipoUsuario.Administrador));
    }

    public static TheoryData<string, string, string, string, string> Invalidos => new()
    {
        { "", "Maria Souza", "Senha@123", "maria@example.com", "Informe o usuário do administrador." },
        { "maria", " ", "Senha@123", "maria@example.com", "Informe o nome completo do administrador." },
        { "maria", "Maria Souza", "fraca", "maria@example.com", "A senha precisa ter ao menos 8 caracteres, com uma letra, um número e um caractere especial." },
        { "maria", "Maria Souza", "Senha@123", null, "O e-mail é obrigatório." },
        { "admin", "Maria Souza", "Senha@123", "maria@example.com", "Já existe um usuário com esse nome." }
    };

    [Theory]
    [MemberData(nameof(Invalidos))]
    public async Task Administrador_invalido_e_recusado_sem_gravar(string username, string fullName, string password, string email, string mensagem)
    {
        using var cliente = Cliente();

        await Recusa(await cliente.PostAsJsonAsync(Rota, Corpo(username, fullName, password, email)), mensagem);
        NadaGravado();
    }

    [Theory]
    [InlineData("UQ_users_user_name", "Já existe um usuário com esse nome.")]
    [InlineData("UQ_User_email", "Já existe um usuário com esse e-mail.")]
    public async Task Indice_unico_violado_vira_recusa_de_regra(string indice, string mensagem)
    {
        _api.Usuarios.Create(Arg.Any<User>()).Throws(new DbUpdateException("Erro ao salvar.",
            new Exception($"Cannot insert duplicate key row with unique index '{indice}'.")));
        using var cliente = Cliente();

        await Recusa(await cliente.PostAsJsonAsync(Rota, Corpo()), mensagem);
        _api.Fila.DidNotReceiveWithAnyArgs().SendMessage(default, default);
    }

    [Fact]
    public async Task Empresa_inexistente_e_recusada_na_lista_e_no_cadastro()
    {
        const string mensagem = "Empresa não encontrada com o ID informado";
        using var cliente = Cliente();

        await Recusa(await cliente.GetAsync(EmpresaInexistente), mensagem);
        await Recusa(await cliente.PostAsJsonAsync(EmpresaInexistente, Corpo()), mensagem);
        _api.Usuarios.DidNotReceiveWithAnyArgs().FindCompanyAdmins(default);
        NadaGravado();
    }
}
