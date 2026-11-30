using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SmartStorage.AuthenticationAPI.Contract;
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.Enum;
using SmartStorage.Shared.VO;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// O token leva o carimbo de sessão do usuário (D-28). Ele precisa sair do banco no login e
/// também no refresh, para que a troca do carimbo derrube a sessão na hora (RF-46).
/// </summary>
public class CarimboDaSessaoTests : IClassFixture<ApiEmMemoria>
{
    private readonly ApiEmMemoria _api;

    private readonly User _usuario;

    public CarimboDaSessaoTests(ApiEmMemoria api)
    {
        _api = api;

        IPasswordHasher hasher;
        using (var escopo = _api.Services.CreateScope())
            hasher = escopo.ServiceProvider.GetRequiredService<IPasswordHasher>();

        _usuario = new User
        {
            Id = 5,
            Username = "carimbo",
            FullName = "Usuário do Carimbo",
            Password = hasher.Hash("carimbo@123"),
            UseType = TipoUsuario.Usuario,
            UseSessionStamp = Guid.NewGuid()
        };

        _api.Usuarios.FindByUsername("carimbo").Returns(_usuario);
        _api.Usuarios.Update(Arg.Any<User>()).Returns(c => c.Arg<User>());
        _api.Usuarios.ClearReceivedCalls();
    }

    private static string CarimboDo(TokenVO token)
        => new JwtSecurityTokenHandler().ReadJwtToken(token.AccessToken).Claims
            .Single(c => c.Type == SessionClaims.SessionStamp).Value;

    [Fact]
    public async Task Login_emite_o_carimbo_do_banco()
    {
        using var cliente = _api.CreateClient();

        var resposta = await cliente.PostAsJsonAsync("/api/auth/v1/signin", new { userName = "carimbo", password = "carimbo@123" });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var token = await resposta.Content.ReadFromJsonAsync<TokenVO>();
        Assert.Equal(_usuario.UseSessionStamp.ToString(), CarimboDo(token!));
    }

    [Fact]
    public async Task Refresh_emite_o_carimbo_do_banco_e_nao_o_do_token_antigo()
    {
        string tokenAntigo;
        using (var escopo = _api.Services.CreateScope())
            tokenAntigo = escopo.ServiceProvider.GetRequiredService<ITokenGenerator>().GenerateAccessToken(
            [
                new Claim(JwtRegisteredClaimNames.UniqueName, "carimbo"),
                new Claim(ClaimTypes.Role, Role.Client),
                new Claim(SessionClaims.SessionStamp, Guid.NewGuid().ToString())
            ]);

        _usuario.RefreshToken = "refresh-do-carimbo";
        _usuario.RefreshTokenExpiryTime = DateTime.Now.AddHours(5);

        using var cliente = _api.CreateClient();
        var resposta = await cliente.PostAsJsonAsync("/api/auth/v1/refresh",
            new { accessToken = tokenAntigo, refreshToken = "refresh-do-carimbo" });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var token = await resposta.Content.ReadFromJsonAsync<TokenVO>();
        Assert.Equal(_usuario.UseSessionStamp.ToString(), CarimboDo(token!));
    }
}
