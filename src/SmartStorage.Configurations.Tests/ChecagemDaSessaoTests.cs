using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using SmartStorage.Configurations.Config;
using SmartStorage.Shared.Auth;

namespace SmartStorage.Configurations.Tests;

/// <summary>
/// A cada requisição, o usuário do token é conferido no banco: ausente, inativo, com carimbo
/// diferente ou de empresa inativa responde 401 mesmo com o token no prazo (RF-46, RF-37, D-29), e o token sem empresa
/// também, porque é por ela que os serviços filtram (RN-32, D-36). O banco é o IUserSessionStore
/// falso; o resto é o AddAuthConfiguration dos cinco serviços.
/// </summary>
public class ChecagemDaSessaoTests : IAsyncLifetime
{
    private const string Segredo = "segredo-dos-testes-com-pelo-menos-32-bytes";

    private static readonly Guid Carimbo = Guid.NewGuid();

    private readonly IUserSessionStore _sessoes = Substitute.For<IUserSessionStore>();

    private WebApplication _app;

    private HttpClient _cliente;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string>
        {
            ["TokenConfigurations:Secret"] = Segredo,
            ["TokenConfigurations:Issuer"] = "Emissor",
            ["TokenConfigurations:Audience"] = "Publico",
        });
        builder.Services.AddAuthConfiguration(builder.Configuration);
        builder.Services.AddScoped(_ => _sessoes);

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapGet("/protegido", () => "ok").RequireAuthorization();
        _app.MapGet("/empresa", (ICompanyContext empresa) => empresa.CompanyId?.ToString() ?? "nenhuma");

        await _app.StartAsync();
        _cliente = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _cliente.Dispose();
        await _app.DisposeAsync();
    }

    private static string Token(string carimbo, string empresa = "1")
    {
        var claims = new List<Claim> { new(JwtRegisteredClaimNames.UniqueName, "fulano") };
        if (carimbo is not null)
            claims.Add(new Claim(SessionClaims.SessionStamp, carimbo));
        if (empresa is not null)
            claims.Add(new Claim(CompanyClaims.CompanyId, empresa));

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = "Emissor",
            Audience = "Publico",
            Expires = DateTime.UtcNow.AddMinutes(60),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Segredo)), SecurityAlgorithms.HmacSha256)
        });
    }

    private async Task<HttpStatusCode> Acessar(string carimbo, string empresa = "1")
    {
        using var requisicao = new HttpRequestMessage(HttpMethod.Get, "/protegido");
        requisicao.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(carimbo, empresa));

        return (await _cliente.SendAsync(requisicao)).StatusCode;
    }

    private void NoBanco(UserSessionState sessao)
        => _sessoes.FindAsync("fulano", Arg.Any<CancellationToken>()).Returns(sessao);

    [Fact]
    public async Task Usuario_ativo_com_o_carimbo_do_banco_passa()
    {
        NoBanco(new UserSessionState(true, Carimbo, true));

        Assert.Equal(HttpStatusCode.OK, await Acessar(Carimbo.ToString()));
        await _sessoes.Received(1).FindAsync("fulano", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Usuario_ausente_do_banco_responde_401()
    {
        NoBanco(null);

        Assert.Equal(HttpStatusCode.Unauthorized, await Acessar(Carimbo.ToString()));
    }

    [Fact]
    public async Task Usuario_inativo_responde_401()
    {
        NoBanco(new UserSessionState(false, Carimbo, true));

        Assert.Equal(HttpStatusCode.Unauthorized, await Acessar(Carimbo.ToString()));
    }

    [Fact]
    public async Task Sessao_aberta_cai_na_requisicao_seguinte_a_empresa_ser_desativada()
    {
        NoBanco(new UserSessionState(true, Carimbo, true));
        Assert.Equal(HttpStatusCode.OK, await Acessar(Carimbo.ToString()));

        NoBanco(new UserSessionState(true, Carimbo, false));
        Assert.Equal(HttpStatusCode.Unauthorized, await Acessar(Carimbo.ToString()));
    }

    [Fact]
    public async Task Carimbo_diferente_do_banco_responde_401()
    {
        NoBanco(new UserSessionState(true, Guid.NewGuid(), true));

        Assert.Equal(HttpStatusCode.Unauthorized, await Acessar(Carimbo.ToString()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("nao-e-um-guid")]
    public async Task Token_sem_carimbo_valido_responde_401(string carimbo)
    {
        NoBanco(new UserSessionState(true, Carimbo, true));

        Assert.Equal(HttpStatusCode.Unauthorized, await Acessar(carimbo));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-3")]
    public async Task Token_sem_empresa_valida_responde_401(string empresa)
    {
        NoBanco(new UserSessionState(true, Carimbo, true));

        Assert.Equal(HttpStatusCode.Unauthorized, await Acessar(Carimbo.ToString(), empresa));
    }

    [Fact]
    public async Task Empresa_da_requisicao_vem_da_claim_do_token()
    {
        NoBanco(new UserSessionState(true, Carimbo, true));

        using var requisicao = new HttpRequestMessage(HttpMethod.Get, "/empresa");
        requisicao.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(Carimbo.ToString(), "7"));

        Assert.Equal("7", await (await _cliente.SendAsync(requisicao)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Sem_token_nao_ha_empresa()
    {
        Assert.Equal("nenhuma", await _cliente.GetStringAsync("/empresa"));
    }
}
