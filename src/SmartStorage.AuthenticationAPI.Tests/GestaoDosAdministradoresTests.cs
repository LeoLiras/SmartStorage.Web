using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SmartStorage.AuthenticationAPI.Contract;
using SmartStorage.AuthenticationAPI.Repositories.Implementations;
using SmartStorage.Configurations.Config;
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.Enum;
using SmartStorage_API.Model.Context;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// O administrador geral desativa, reativa e redefine a senha dos administradores de qualquer
/// empresa, e de mais ninguém (RF-49, D-41).
/// </summary>
public class GestaoDosAdministradoresTests : IDisposable
{
    private const string NaoEncontrado = "Usuário não encontrado com o ID informado";
    private const string SenhaAtual = "Senha@123";
    private const string Desativar = """{ "active": false }""";
    private const string Reativar = """{ "active": true }""";
    private const string NovaSenha = """{ "newPassword": "NovaSenha@1" }""";

    private readonly ApiComSessao _api = new();
    private readonly IPasswordHasher _hasher;

    private readonly User _geral;
    private readonly User _rita;
    private readonly User _operador;
    private readonly User _vizinho;

    public GestaoDosAdministradoresTests()
    {
        using (var escopo = _api.Services.CreateScope())
            _hasher = escopo.ServiceProvider.GetRequiredService<IPasswordHasher>();

        _geral = NovoUsuario(5, "admingeral", 1, TipoUsuario.AdministradorGeral);
        _rita = NovoUsuario(7, "rita", 2, TipoUsuario.Administrador);
        _operador = NovoUsuario(8, "operador", 2, TipoUsuario.Usuario);
        _vizinho = NovoUsuario(9, "vizinho", 1, TipoUsuario.Usuario);

        User[] usuarios = [_geral, _rita, _operador, _vizinho];

        // O FindById daria os da empresa do geral, e o recorte por tipo é o da consulta de verdade.
        _api.Usuarios.FindById(Arg.Any<long>())
            .Returns(c => usuarios.SingleOrDefault(u => u.Id == c.Arg<long>() && u.UseComId == 1));
        _api.Usuarios.FindAdminById(Arg.Any<long>())
            .Returns(c => UserRepository.Admins(usuarios.AsQueryable()).SingleOrDefault(u => u.Id == c.Arg<long>()));
        _api.Usuarios.Update(Arg.Any<User>()).Returns(c => c.Arg<User>());

        // A checagem da sessão de verdade, lendo o usuário em memória como leria o banco.
        _api.Sessoes.FindAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(c =>
        {
            var usuario = usuarios.Single(u => u.Username == c.Arg<string>());
            return new UserSessionState(usuario.UseActive, usuario.UseSessionStamp, true);
        });
        _api.Usuarios.FindByUsername(Arg.Any<string>())
            .Returns(c => usuarios.SingleOrDefault(u => u.Username == c.Arg<string>()));
        _api.Usuarios.ClearReceivedCalls();
    }

    public void Dispose() => _api.Dispose();

    private User NovoUsuario(long id, string username, int empresa, TipoUsuario tipo) => new()
    {
        Id = id,
        Username = username,
        FullName = username,
        Password = _hasher.Hash(SenhaAtual),
        RefreshToken = "refresh-" + username,
        UseComId = empresa,
        UseType = tipo,
        UseSessionStamp = Guid.NewGuid()
    };

    private HttpClient Cliente(User usuario)
    {
        using var escopo = _api.Services.CreateScope();
        var token = escopo.ServiceProvider.GetRequiredService<ITokenGenerator>().GenerateAccessToken(
        [
            new Claim(JwtRegisteredClaimNames.UniqueName, usuario.Username),
            new Claim(ClaimTypes.Role, usuario.UseType.ToString()),
            new Claim(CompanyClaims.CompanyId, usuario.UseComId.ToString()),
            new Claim(SessionClaims.SessionStamp, usuario.UseSessionStamp.ToString())
        ]);

        var cliente = _api.CreateClient();
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return cliente;
    }

    private static async Task<HttpResponseMessage> Enviar(HttpClient cliente, string metodo, string rota, string corpo = null)
    {
        using var requisicao = new HttpRequestMessage(new HttpMethod(metodo), "/api/auth/v1" + rota);
        if (corpo is not null)
            requisicao.Content = new StringContent(corpo, new MediaTypeHeaderValue("application/json"));

        return await cliente.SendAsync(requisicao);
    }

    private static async Task Recusa(HttpResponseMessage resposta, string mensagem)
    {
        Assert.Equal(mensagem, await resposta.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
    }

    [Theory]
    [InlineData("PATCH", "/7/active", Desativar)]
    [InlineData("PUT", "/7/password", NovaSenha)]
    public async Task Administrador_de_outra_empresa_perde_a_sessao_na_requisicao_seguinte(string metodo, string rota, string corpo)
    {
        using var geral = Cliente(_geral);
        using var rita = Cliente(_rita);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(rita, "GET", "/my-account")).StatusCode);

        var resposta = await Enviar(geral, metodo, rota, corpo);
        var json = await resposta.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal(7, JsonDocument.Parse(json).RootElement.GetProperty("id").GetInt64());
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        _api.Usuarios.Received(1).Update(_rita);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Enviar(rita, "GET", "/my-account")).StatusCode);
        Assert.Null(_rita.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(geral, "GET", "/my-account")).StatusCode);
    }

    [Fact]
    public async Task Desativar_e_reativar_mudam_so_a_situacao()
    {
        using var geral = Cliente(_geral);

        await Enviar(geral, "PATCH", "/7/active", Desativar);
        Assert.False(_rita.UseActive);

        var resposta = await Enviar(geral, "PATCH", "/7/active", Reativar);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.True(_rita.UseActive);
        Assert.True(_hasher.Verify(SenhaAtual, _rita.Password));
        Assert.Equal(2, _rita.UseComId);
        Assert.Equal(TipoUsuario.Administrador, _rita.UseType);
    }

    [Fact]
    public async Task Senha_redefinida_passa_a_valer()
    {
        using var geral = Cliente(_geral);

        Assert.Equal(HttpStatusCode.OK, (await Enviar(geral, "PUT", "/7/password", NovaSenha)).StatusCode);

        Assert.True(_hasher.Verify("NovaSenha@1", _rita.Password));
    }

    [Theory]
    [InlineData(SenhaAtual, "A nova senha precisa ser diferente da atual.")]
    [InlineData("fraca", "A senha precisa ter ao menos 8 caracteres, com uma letra, um número e um caractere especial.")]
    public async Task Senha_igual_a_atual_ou_fora_da_regra_e_recusada(string senha, string mensagem)
    {
        var carimbo = _rita.UseSessionStamp;
        using var geral = Cliente(_geral);

        await Recusa(await Enviar(geral, "PUT", "/7/password", JsonSerializer.Serialize(new { newPassword = senha })), mensagem);

        Assert.True(_hasher.Verify(SenhaAtual, _rita.Password));
        Assert.Equal(carimbo, _rita.UseSessionStamp);
        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
    }

    // Usuário comum de outra empresa, usuário comum da empresa do geral, o próprio geral e um id
    // que não existe: a resposta é a mesma.
    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(5)]
    [InlineData(99)]
    public async Task Alvo_que_nao_e_administrador_responde_como_inexistente(long id)
    {
        using var geral = Cliente(_geral);

        await Recusa(await Enviar(geral, "PATCH", $"/{id}/active", Desativar), NaoEncontrado);
        await Recusa(await Enviar(geral, "PUT", $"/{id}/password", NovaSenha), NaoEncontrado);

        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
    }

    [Fact]
    public async Task Administrador_de_empresa_continua_preso_na_dele()
    {
        using var admin = Cliente(NovoAdministradorDaEmpresa1());

        await Recusa(await Enviar(admin, "PATCH", "/7/active", Desativar), NaoEncontrado);
        await Recusa(await Enviar(admin, "PUT", "/7/password", NovaSenha), NaoEncontrado);

        _api.Usuarios.DidNotReceiveWithAnyArgs().FindAdminById(default);
        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
    }

    private User NovoAdministradorDaEmpresa1()
    {
        var admin = NovoUsuario(1, "admin", 1, TipoUsuario.Administrador);
        _api.Sessoes.FindAsync("admin", Arg.Any<CancellationToken>())
            .Returns(new UserSessionState(true, admin.UseSessionStamp, true));
        return admin;
    }

    [Theory]
    [InlineData("GET", "", null)]
    [InlineData("GET", "/7", null)]
    [InlineData("DELETE", "/7", null)]
    [InlineData("POST", "/update-credentials/7", """{ "fullName": "Outra", "type": 0 }""")]
    public async Task As_demais_rotas_de_usuario_continuam_fechadas_ao_geral(string metodo, string rota, string corpo)
    {
        using var geral = Cliente(_geral);

        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(geral, metodo, rota, corpo)).StatusCode);
    }

    private sealed class EmpresaDoGeral : ICompanyContext
    {
        public int? CompanyId => 1;
    }

    // Só o SQL montado pelo EF, sem banco: o filtro da empresa do token esconderia o alvo.
    [Fact]
    public void A_busca_do_alvo_filtra_pelo_tipo_e_nao_pela_empresa_do_token()
    {
        using var contexto = new SmartStorageContext(
            new DbContextOptionsBuilder<SmartStorageContext>().UseSqlServer("Server=nenhum;Database=nenhum").Options,
            new EmpresaDoGeral());

        var sql = UserRepository.Admins(contexto.Users).ToQueryString();
        var filtro = sql[sql.IndexOf("WHERE", StringComparison.Ordinal)..];

        Assert.Contains("[UseType] = ", filtro);
        Assert.DoesNotContain("[UseComId]", filtro);
    }
}
