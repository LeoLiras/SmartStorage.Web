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
/// O usuário inativo não entra nem renova a sessão, e o login responde como se a senha estivesse
/// errada, para não revelar quais usuários existem (D-31).
/// </summary>
public class UsuarioInativoTests : IClassFixture<ApiEmMemoria>
{
    private readonly ApiEmMemoria _api;

    private readonly User _inativo;

    public UsuarioInativoTests(ApiEmMemoria api)
    {
        _api = api;

        IPasswordHasher hasher;
        using (var escopo = _api.Services.CreateScope())
            hasher = escopo.ServiceProvider.GetRequiredService<IPasswordHasher>();

        _inativo = new User
        {
            Id = 6,
            Username = "inativo",
            FullName = "Usuário Inativo",
            Password = hasher.Hash("inativo@123"),
            RefreshToken = "refresh-do-inativo",
            RefreshTokenExpiryTime = DateTime.Now.AddHours(5),
            UseType = TipoUsuario.Usuario,
            UseActive = false
        };

        _api.Usuarios.FindByUsername("inativo").Returns(_inativo);
        _api.Usuarios.Update(Arg.Any<User>()).Returns(c => c.Arg<User>());
        _api.Usuarios.ClearReceivedCalls();
    }

    private async Task<(HttpStatusCode Status, string Corpo)> Entrar(string senha)
    {
        using var cliente = _api.CreateClient();

        var resposta = await cliente.PostAsJsonAsync("/api/auth/v1/signin", new { userName = "inativo", password = senha });

        // O 401 sai como ProblemDetails, e o traceId muda a cada requisição: o resto tem de ser igual.
        var corpo = JsonNode.Parse(await resposta.Content.ReadAsStringAsync())!.AsObject();
        corpo.Remove("traceId");

        return (resposta.StatusCode, corpo.ToJsonString());
    }

    [Fact]
    public async Task Login_do_inativo_responde_401_igual_a_senha_errada()
    {
        var senhaCerta = await Entrar("inativo@123");
        var senhaErrada = await Entrar("senha-errada");

        Assert.Equal(HttpStatusCode.Unauthorized, senhaCerta.Status);
        Assert.Equal(senhaErrada, senhaCerta);
        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
        Assert.Equal("refresh-do-inativo", _inativo.RefreshToken);
    }

    [Fact]
    public async Task Refresh_do_inativo_responde_401_sem_renovar()
    {
        string accessToken;
        using (var escopo = _api.Services.CreateScope())
            accessToken = escopo.ServiceProvider.GetRequiredService<ITokenGenerator>().GenerateAccessToken(
            [
                new Claim(JwtRegisteredClaimNames.UniqueName, "inativo"),
                new Claim(ClaimTypes.Role, Role.Client)
            ]);

        using var cliente = _api.CreateClient();
        var resposta = await cliente.PostAsJsonAsync("/api/auth/v1/refresh",
            new { accessToken, refreshToken = "refresh-do-inativo" });

        Assert.Equal(HttpStatusCode.Unauthorized, resposta.StatusCode);
        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
    }
}
