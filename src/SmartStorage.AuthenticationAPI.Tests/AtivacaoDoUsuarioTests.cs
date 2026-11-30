using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SmartStorage.AuthenticationAPI.Contract;
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.Enum;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// O administrador ativa e desativa usuários pelo PATCH {userId}/active (D-31). Desativar troca o
/// carimbo de sessão e zera o refresh token, para a sessão cair na hora (RF-46, D-28).
/// </summary>
public class AtivacaoDoUsuarioTests : IClassFixture<ApiEmMemoria>
{
    private static readonly Guid Carimbo = Guid.NewGuid();

    private readonly ApiEmMemoria _api;

    private readonly User _maria;

    private readonly User _admin;

    public AtivacaoDoUsuarioTests(ApiEmMemoria api)
    {
        _api = api;

        _maria = new User
        {
            Id = 3,
            Username = "maria",
            FullName = "Maria Souza",
            Password = "hash-da-maria",
            RefreshToken = "refresh-da-maria",
            UseType = TipoUsuario.Usuario,
            UseSessionStamp = Carimbo
        };

        _admin = new User
        {
            Id = 1,
            Username = "admin",
            FullName = "Administrador",
            Password = "hash-do-admin",
            RefreshToken = "refresh-do-admin",
            UseType = TipoUsuario.Administrador,
            UseSessionStamp = Carimbo
        };

        _api.Usuarios.FindById(3).Returns(_maria);
        _api.Usuarios.FindById(1).Returns(_admin);
        _api.Usuarios.FindById(99).Returns((User)null);
        _api.Usuarios.Update(Arg.Any<User>()).Returns(c => c.Arg<User>());
        _api.Usuarios.ClearReceivedCalls();
    }

    private HttpClient Cliente(string username, string papel)
    {
        using var escopo = _api.Services.CreateScope();

        var token = escopo.ServiceProvider.GetRequiredService<ITokenGenerator>().GenerateAccessToken(
        [
            new Claim(JwtRegisteredClaimNames.UniqueName, username),
            new Claim(ClaimTypes.Role, papel)
        ]);

        var cliente = _api.CreateClient();
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return cliente;
    }

    private static Task<HttpResponseMessage> Patch(HttpClient cliente, long userId, object corpo)
        => cliente.PatchAsJsonAsync($"/api/auth/v1/{userId}/active", corpo);

    [Fact]
    public async Task Desativar_troca_o_carimbo_e_zera_o_refresh_token()
    {
        using var cliente = Cliente("admin", Role.Admin);

        var resposta = await Patch(cliente, 3, new { active = false });
        var json = await resposta.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.False(_maria.UseActive);
        Assert.NotEqual(Carimbo, _maria.UseSessionStamp);
        Assert.NotEqual(Guid.Empty, _maria.UseSessionStamp);
        Assert.Null(_maria.RefreshToken);
        _api.Usuarios.Received(1).Update(_maria);

        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("refreshToken", json, StringComparison.OrdinalIgnoreCase);
        var conta = JsonDocument.Parse(json).RootElement;
        Assert.Equal(3, conta.GetProperty("id").GetInt64());
        Assert.False(conta.GetProperty("active").GetBoolean());
    }

    [Fact]
    public async Task Reativar_deixa_o_usuario_ativo()
    {
        _maria.UseActive = false;
        using var cliente = Cliente("admin", Role.Admin);

        var resposta = await Patch(cliente, 3, new { active = true });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.True(_maria.UseActive);
        Assert.True(JsonDocument.Parse(await resposta.Content.ReadAsStringAsync()).RootElement.GetProperty("active").GetBoolean());
        _api.Usuarios.Received(1).Update(_maria);
    }

    [Fact]
    public async Task Desativar_a_si_mesmo_responde_400_sem_gravar()
    {
        using var cliente = Cliente("admin", Role.Admin);

        var resposta = await Patch(cliente, 1, new { active = false });

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.Equal("Você não pode desativar a própria conta.", await resposta.Content.ReadAsStringAsync());
        Assert.True(_admin.UseActive);
        Assert.Equal(Carimbo, _admin.UseSessionStamp);
        Assert.Equal("refresh-do-admin", _admin.RefreshToken);
        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
    }

    [Fact]
    public async Task Usuario_comum_recebe_403_sem_gravar()
    {
        using var cliente = Cliente("usuario", Role.Client);

        var resposta = await Patch(cliente, 3, new { active = false });

        Assert.Equal(HttpStatusCode.Forbidden, resposta.StatusCode);
        Assert.Empty(_api.Usuarios.ReceivedCalls());
    }

    [Fact]
    public async Task Corpo_sem_active_responde_400_sem_desativar()
    {
        using var cliente = Cliente("admin", Role.Admin);

        var resposta = await Patch(cliente, 3, new { });

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.Contains("Informe se o usuário fica ativo.", await resposta.Content.ReadAsStringAsync());
        Assert.True(_maria.UseActive);
        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
    }

    [Fact]
    public async Task Usuario_inexistente_responde_400_sem_gravar()
    {
        using var cliente = Cliente("admin", Role.Admin);

        var resposta = await Patch(cliente, 99, new { active = false });

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.Equal("Usuário não encontrado com o ID informado", await resposta.Content.ReadAsStringAsync());
        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
    }
}
