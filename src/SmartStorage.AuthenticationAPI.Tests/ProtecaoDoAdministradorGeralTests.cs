using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SmartStorage.AuthenticationAPI.Contract;
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.Enum;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// O administrador geral do seed é da empresa padrão, então o filtro por empresa não o esconde do
/// administrador dela; quem impede que ele assuma a conta é a recusa por tipo.
/// </summary>
public class ProtecaoDoAdministradorGeralTests : IClassFixture<ApiEmMemoria>
{
    private static readonly Guid Carimbo = Guid.NewGuid();

    private readonly ApiEmMemoria _api;

    private readonly User _geral = new()
    {
        Id = 5,
        Username = "admingeral",
        FullName = "Administrador Geral",
        Password = "hash-do-geral",
        RefreshToken = "refresh-do-geral",
        UseType = TipoUsuario.AdministradorGeral,
        UseSessionStamp = Carimbo
    };

    public ProtecaoDoAdministradorGeralTests(ApiEmMemoria api)
    {
        _api = api;
        _api.Usuarios.FindById(5).Returns(_geral);
        _api.Usuarios.Update(Arg.Any<User>()).Returns(c => c.Arg<User>());
        _api.Usuarios.ClearReceivedCalls();
    }

    private HttpClient Administrador()
    {
        using var escopo = _api.Services.CreateScope();

        var token = escopo.ServiceProvider.GetRequiredService<ITokenGenerator>().GenerateAccessToken(
        [
            new Claim(JwtRegisteredClaimNames.UniqueName, "admin"),
            new Claim(ClaimTypes.Role, Role.Admin)
        ]);

        var cliente = _api.CreateClient();
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return cliente;
    }

    [Theory]
    [InlineData("POST", "update-credentials/5", """{ "fullName": "Rebaixado", "type": 0 }""")]
    [InlineData("PUT", "5/password", """{ "newPassword": "Senha@1234" }""")]
    [InlineData("PATCH", "5/active", """{ "active": false }""")]
    [InlineData("DELETE", "5", null)]
    public async Task Administrador_da_empresa_nao_gerencia_o_geral(string metodo, string rota, string corpo)
    {
        using var cliente = Administrador();
        using var requisicao = new HttpRequestMessage(new HttpMethod(metodo), $"/api/auth/v1/{rota}");
        if (corpo is not null)
            requisicao.Content = new StringContent(corpo, new MediaTypeHeaderValue("application/json"));

        var resposta = await cliente.SendAsync(requisicao);

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.Equal("Usuário não encontrado com o ID informado", await resposta.Content.ReadAsStringAsync());

        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
        _api.Usuarios.DidNotReceive().Delete(Arg.Any<long>());
        Assert.Equal("Administrador Geral", _geral.FullName);
        Assert.Equal(TipoUsuario.AdministradorGeral, _geral.UseType);
        Assert.Equal("hash-do-geral", _geral.Password);
        Assert.Equal("refresh-do-geral", _geral.RefreshToken);
        Assert.Equal(Carimbo, _geral.UseSessionStamp);
        Assert.True(_geral.UseActive);
    }
}
