using System.Text.Json;

namespace SmartStorage.APIGateway.Tests;

/// <summary>
/// O limite de tentativas dos endpoints anônimos de e-mail é por IP (RN-35), e a
/// AuthenticationAPI só vê o IP do cliente no X-Forwarded-For que o gateway preenche; sem ele,
/// todo mundo cairia no mesmo limite.
/// </summary>
public class IpDoClienteTests
{
    public static TheoryData<string, string> RotasLimitadas()
    {
        var dados = new TheoryData<string, string>();
        foreach (var arquivo in new[] { "appsettings.json", "appsettings.Docker.json" })
            foreach (var rota in new[] { "confirm-email", "resend-confirmation", "forgot-password", "reset-password" })
                dados.Add(arquivo, "/api/auth/v1/" + rota);
        return dados;
    }

    [Theory]
    [MemberData(nameof(RotasLimitadas))]
    public void Rota_anonima_de_e_mail_repassa_o_ip_do_cliente(string arquivo, string caminho)
    {
        var conteudo = RepositoryFiles.ReadFromSolutionFolder("SmartStorage.APIGateway", arquivo);
        using var documento = JsonDocument.Parse(conteudo, RouteParity.ReadOptions);

        var rota = Assert.Single(documento.RootElement.GetProperty("Routes").EnumerateArray(),
            r => r.GetProperty("UpstreamPathTemplate").GetString() == caminho);

        Assert.True(rota.TryGetProperty("UpstreamHeaderTransform", out var cabecalhos), "rota sem UpstreamHeaderTransform");
        Assert.Equal("{RemoteIpAddress}", cabecalhos.GetProperty("X-Forwarded-For").GetString());
    }
}
