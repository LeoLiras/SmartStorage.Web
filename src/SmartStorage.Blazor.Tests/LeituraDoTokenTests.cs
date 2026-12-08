using System.Text;
using Microsoft.JSInterop;
using NSubstitute;
using SmartStorage.Blazor.Provider;

namespace SmartStorage.Blazor.Tests;

/// <summary>
/// O JWT vem em base64url, e o AuthStateProvider o lia como base64 comum: quem era de uma empresa
/// com acento no nome, que vai numa claim, não conseguia entrar (Format_BadBase64Char).
/// </summary>
public class LeituraDoTokenTests
{
    private static string Base64Url(string json)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [Fact]
    public void Token_com_os_caracteres_do_base64url_e_lido()
    {
        const string empresa = "São João ~~~ ???";
        var conteudo = Base64Url($$"""{"unique_name":"maria","company_name":"{{empresa}}"}""");

        // Sem os dois, o teste não provaria nada.
        Assert.Contains('-', conteudo);
        Assert.Contains('_', conteudo);

        var estado = new AuthStateProvider(Substitute.For<IJSRuntime>()).CreateAuthenticationState($"{Base64Url("{}")}.{conteudo}.assinatura");

        Assert.Equal("maria", estado.User.FindFirst("unique_name")?.Value);
        Assert.Equal(empresa, estado.User.FindFirst("company_name")?.Value);
    }
}
