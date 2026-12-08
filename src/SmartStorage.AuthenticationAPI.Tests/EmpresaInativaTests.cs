using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SmartStorage.AuthenticationAPI.Contract;
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.Enum;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// Usuário de empresa inativa não entra nem renova a sessão (RF-37). O aviso só sai com usuário e
/// senha certos; sem eles a resposta é a genérica, para o login não revelar usuários (D-51).
/// </summary>
public class EmpresaInativaTests : IClassFixture<ApiEmMemoria>
{
    private readonly ApiEmMemoria _api;

    private readonly User _usuario;

    public EmpresaInativaTests(ApiEmMemoria api)
    {
        _api = api;

        IPasswordHasher hasher;
        using (var escopo = _api.Services.CreateScope())
            hasher = escopo.ServiceProvider.GetRequiredService<IPasswordHasher>();

        _usuario = new User
        {
            Id = 9,
            Username = "fechada",
            FullName = "Usuário da Empresa Fechada",
            Password = hasher.Hash("fechada@123"),
            RefreshToken = "refresh-da-fechada",
            RefreshTokenExpiryTime = DateTime.Now.AddHours(5),
            UseType = TipoUsuario.Administrador,
            UseComId = 8
        };

        _api.Usuarios.FindByUsername("fechada").Returns(_usuario);
        _api.Usuarios.FindCompanyName(8).Returns("Empresa Oito");
        _api.Usuarios.IsCompanyActive(8).Returns(false);
        _api.Usuarios.Update(Arg.Any<User>()).Returns(c => c.Arg<User>());
        _api.Usuarios.ClearReceivedCalls();
    }

    private async Task<(HttpStatusCode Status, string Corpo)> Entrar(string username, string senha)
    {
        using var cliente = _api.CreateClient();

        var resposta = await cliente.PostAsJsonAsync("/api/auth/v1/signin", new { userName = username, password = senha });

        return (resposta.StatusCode, await resposta.Content.ReadAsStringAsync());
    }

    private static string SemTraceId(string corpo)
    {
        var json = JsonNode.Parse(corpo)!.AsObject();
        json.Remove("traceId");
        return json.ToJsonString();
    }

    private async Task<HttpStatusCode> Renovar()
    {
        string accessToken;
        using (var escopo = _api.Services.CreateScope())
            accessToken = escopo.ServiceProvider.GetRequiredService<ITokenGenerator>().GenerateAccessToken(
            [
                new Claim(JwtRegisteredClaimNames.UniqueName, "fechada"),
                new Claim(ClaimTypes.Role, Role.Admin)
            ]);

        using var cliente = _api.CreateClient();
        var resposta = await cliente.PostAsJsonAsync("/api/auth/v1/refresh",
            new { accessToken, refreshToken = "refresh-da-fechada" });

        return resposta.StatusCode;
    }

    [Fact]
    public async Task Login_com_a_senha_certa_avisa_que_a_empresa_esta_inativa()
    {
        var resposta = await Entrar("fechada", "fechada@123");

        Assert.Equal((HttpStatusCode.BadRequest, "Empresa inativa."), resposta);
        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
    }

    [Fact]
    public async Task Login_com_a_senha_errada_responde_igual_ao_usuario_inexistente()
    {
        var senhaErrada = await Entrar("fechada", "senha-errada");
        var inexistente = await Entrar("ninguem", "senha-errada");

        Assert.Equal(HttpStatusCode.Unauthorized, senhaErrada.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, inexistente.Status);
        Assert.Equal(SemTraceId(inexistente.Corpo), SemTraceId(senhaErrada.Corpo));
    }

    [Fact]
    public async Task Usuario_inativo_da_empresa_inativa_recebe_a_resposta_generica()
    {
        _usuario.UseActive = false;

        Assert.Equal(HttpStatusCode.Unauthorized, (await Entrar("fechada", "fechada@123")).Status);
    }

    [Fact]
    public async Task Refresh_responde_401_sem_renovar()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await Renovar());
        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
    }

    [Fact]
    public async Task Empresa_reativada_volta_a_entrar_e_a_renovar()
    {
        _api.Usuarios.IsCompanyActive(8).Returns(true);

        Assert.Equal(HttpStatusCode.OK, await Renovar());
        Assert.Equal(HttpStatusCode.OK, (await Entrar("fechada", "fechada@123")).Status);
    }
}
