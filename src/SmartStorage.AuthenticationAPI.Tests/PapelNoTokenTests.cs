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
/// O papel do token sai do TipoUsuario (D-36). O administrador geral tem o seu: com o papel de
/// Administrador, ele entraria nas rotas que são só do administrador da empresa.
/// </summary>
public class PapelNoTokenTests : IClassFixture<ApiEmMemoria>
{
    private readonly ApiEmMemoria _api;

    private readonly User _usuario;

    public PapelNoTokenTests(ApiEmMemoria api)
    {
        _api = api;

        IPasswordHasher hasher;
        using (var escopo = _api.Services.CreateScope())
            hasher = escopo.ServiceProvider.GetRequiredService<IPasswordHasher>();

        _usuario = new User
        {
            Id = 8,
            Username = "papel",
            FullName = "Usuário do Papel",
            Password = hasher.Hash("papel@123"),
            UseSessionStamp = Guid.NewGuid(),
            UseComId = 7
        };

        _api.Usuarios.FindByUsername("papel").Returns(_usuario);
        _api.Usuarios.FindCompanyName(7).Returns("Empresa Sete");
        _api.Usuarios.Update(Arg.Any<User>()).Returns(c => c.Arg<User>());
    }

    [Theory]
    [InlineData(TipoUsuario.Usuario, Role.Client)]
    [InlineData(TipoUsuario.Administrador, Role.Admin)]
    [InlineData(TipoUsuario.AdministradorGeral, Role.GeneralAdmin)]
    public async Task Login_emite_so_o_papel_do_tipo_do_usuario(TipoUsuario tipo, string papel)
    {
        _usuario.UseType = tipo;
        using var cliente = _api.CreateClient();

        var resposta = await cliente.PostAsJsonAsync("/api/auth/v1/signin", new { userName = "papel", password = "papel@123" });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var token = await resposta.Content.ReadFromJsonAsync<TokenVO>();
        var papeis = new JwtSecurityTokenHandler().ReadJwtToken(token!.AccessToken).Claims
            .Where(c => c.Type is ClaimTypes.Role or "role")
            .Select(c => c.Value);
        Assert.Equal([papel], papeis);
    }
}
