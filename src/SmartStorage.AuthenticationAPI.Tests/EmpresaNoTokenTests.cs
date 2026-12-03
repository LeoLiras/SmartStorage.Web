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
/// O token leva a empresa do usuário (D-36), e ela sai do banco no login e no refresh: é
/// por ela que os serviços filtram, então o token antigo não pode decidir a empresa.
/// </summary>
public class EmpresaNoTokenTests : IClassFixture<ApiEmMemoria>
{
    private readonly ApiEmMemoria _api;

    private readonly User _usuario;

    public EmpresaNoTokenTests(ApiEmMemoria api)
    {
        _api = api;

        IPasswordHasher hasher;
        using (var escopo = _api.Services.CreateScope())
            hasher = escopo.ServiceProvider.GetRequiredService<IPasswordHasher>();

        _usuario = new User
        {
            Id = 6,
            Username = "empresa",
            FullName = "Usuário da Empresa",
            Password = hasher.Hash("empresa@123"),
            UseType = TipoUsuario.Usuario,
            UseSessionStamp = Guid.NewGuid(),
            UseComId = 7
        };

        _api.Usuarios.FindByUsername("empresa").Returns(_usuario);
        _api.Usuarios.FindCompanyName(7).Returns("Empresa Sete");
        _api.Usuarios.Update(Arg.Any<User>()).Returns(c => c.Arg<User>());
        _api.Usuarios.ClearReceivedCalls();
    }

    private static (string Id, string Nome) EmpresaDo(TokenVO token)
    {
        var claims = new JwtSecurityTokenHandler().ReadJwtToken(token.AccessToken).Claims.ToList();

        return (claims.Single(c => c.Type == CompanyClaims.CompanyId).Value,
                claims.Single(c => c.Type == CompanyClaims.CompanyName).Value);
    }

    [Fact]
    public async Task Login_emite_a_empresa_do_usuario_no_banco()
    {
        using var cliente = _api.CreateClient();

        var resposta = await cliente.PostAsJsonAsync("/api/auth/v1/signin", new { userName = "empresa", password = "empresa@123" });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var token = await resposta.Content.ReadFromJsonAsync<TokenVO>();
        Assert.Equal(("7", "Empresa Sete"), EmpresaDo(token!));
    }

    [Fact]
    public async Task Refresh_emite_a_empresa_do_banco_e_nao_a_do_token_antigo()
    {
        string tokenAntigo;
        using (var escopo = _api.Services.CreateScope())
            tokenAntigo = escopo.ServiceProvider.GetRequiredService<ITokenGenerator>().GenerateAccessToken(
            [
                new Claim(JwtRegisteredClaimNames.UniqueName, "empresa"),
                new Claim(ClaimTypes.Role, Role.Client),
                new Claim(SessionClaims.SessionStamp, _usuario.UseSessionStamp.ToString()),
                new Claim(CompanyClaims.CompanyId, "1"),
                new Claim(CompanyClaims.CompanyName, "Outra Empresa")
            ]);

        _usuario.RefreshToken = "refresh-da-empresa";
        _usuario.RefreshTokenExpiryTime = DateTime.Now.AddHours(5);

        using var cliente = _api.CreateClient();
        var resposta = await cliente.PostAsJsonAsync("/api/auth/v1/refresh",
            new { accessToken = tokenAntigo, refreshToken = "refresh-da-empresa" });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var token = await resposta.Content.ReadFromJsonAsync<TokenVO>();
        Assert.Equal(("7", "Empresa Sete"), EmpresaDo(token!));
    }
}
