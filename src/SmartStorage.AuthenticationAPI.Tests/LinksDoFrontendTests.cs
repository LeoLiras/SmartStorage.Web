using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SmartStorage.AuthenticationAPI.Contract;
using SmartStorage.AuthenticationAPI.Contract.Tools;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// Os links dos e-mails saem do Frontend:BaseUrl, nunca do Host da requisição (D-38).
/// </summary>
public class LinksDoFrontendTests : IClassFixture<ApiEmMemoria>
{
    private readonly ApiEmMemoria _api;

    public LinksDoFrontendTests(ApiEmMemoria api) => _api = api;

    [Fact]
    public void Links_saem_do_endereco_configurado()
    {
        var links = new FrontendLinks("https://smartstorage.example.com");

        Assert.Equal("https://smartstorage.example.com/user/confirm-email?token=abc-_1", links.ConfirmEmail("abc-_1"));
        Assert.Equal("https://smartstorage.example.com/user/reset-password?token=abc-_1", links.ResetPassword("abc-_1"));
    }

    [Theory]
    [InlineData("https://smartstorage.example.com/")]
    [InlineData("https://smartstorage.example.com")]
    public void Barra_no_fim_do_endereco_nao_duplica(string baseUrl)
    {
        var links = new FrontendLinks(baseUrl);

        Assert.Equal("https://smartstorage.example.com/user/confirm-email?token=t", links.ConfirmEmail("t"));
    }

    [Fact]
    public void Endereco_com_caminho_mantem_o_caminho()
    {
        var links = new FrontendLinks("https://example.com/smartstorage/");

        Assert.Equal("https://example.com/smartstorage/user/reset-password?token=t", links.ResetPassword("t"));
    }

    [Fact]
    public void Token_vai_codificado_na_query()
    {
        var links = new FrontendLinks("https://example.com");

        Assert.Equal("https://example.com/user/confirm-email?token=a%2Bb%26c%3Dd", links.ConfirmEmail("a+b&c=d"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Endereco_ausente_derruba_o_startup(string baseUrl)
    {
        var erro = Assert.Throws<InvalidOperationException>(() => new FrontendLinks(baseUrl));

        Assert.Contains("Frontend:BaseUrl não configurado", erro.Message);
    }

    [Theory]
    [InlineData("localhost:5000")]
    [InlineData("/user")]
    [InlineData("ftp://example.com")]
    public void Endereco_que_nao_e_http_absoluto_derruba_o_startup(string baseUrl)
    {
        var erro = Assert.Throws<InvalidOperationException>(() => new FrontendLinks(baseUrl));

        Assert.Equal("Frontend:BaseUrl precisa ser um endereço absoluto http ou https.", erro.Message);
    }

    [Fact]
    public void API_monta_os_links_pela_configuracao_compartilhada()
    {
        var links = _api.Services.GetRequiredService<IFrontendLinks>();

        Assert.StartsWith($"{BaseUrlCompartilhada()}/user/confirm-email?token=", links.ConfirmEmail("t"));
    }

    private static string BaseUrlCompartilhada()
    {
        var arquivo = Path.Combine(AppContext.BaseDirectory, "appsettings.Shared.json");
        using var json = JsonDocument.Parse(File.ReadAllText(arquivo));

        return json.RootElement.GetProperty("Frontend").GetProperty("BaseUrl").GetString()!.TrimEnd('/');
    }
}
