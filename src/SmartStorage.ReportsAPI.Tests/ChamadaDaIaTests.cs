using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SmartStorage.ReportsAPI.Config;
using SmartStorage.ReportsAPI.Services.IServices;

namespace SmartStorage.ReportsAPI.Tests;

// Pelo registro de verdade, com só a rede trocada: o endereço e o prazo moram nele.
public class ChamadaDaIaTests
{
    private readonly AiApiFalsa _aiApi = new();

    private ServiceProvider Monta(string url = "http://aiapi:8080", string autorizacao = "Bearer token-do-usuario")
    {
        var configuracao = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string> { ["ServiceUrls:AIAPI"] = url })
            .Build();

        var servicos = new ServiceCollection().AddLogging().AddAiService(configuracao);
        servicos.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => _aiApi));

        var requisicao = new DefaultHttpContext();
        if (autorizacao is not null)
            requisicao.Request.Headers.Authorization = autorizacao;
        servicos.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = requisicao });

        return servicos.BuildServiceProvider();
    }

    [Fact]
    public async Task Pergunta_vai_a_aiapi_com_o_token_do_usuario_e_volta_o_texto()
    {
        using var servicos = Monta();

        var resposta = await servicos.GetRequiredService<IAiService>().AskAI("Resuma as vendas.");

        Assert.Equal("O capacete foi o mais vendido.", resposta);
        Assert.Equal(HttpMethod.Post, _aiApi.Metodo);
        Assert.Equal("http://aiapi:8080/api/storage/ai/v1/analyse-sales", _aiApi.Url);
        Assert.Equal("Bearer token-do-usuario", _aiApi.Autorizacao);
        Assert.Equal("Resuma as vendas.", JsonDocument.Parse(_aiApi.Corpo).RootElement.GetProperty("aiQuestion").GetString());
    }

    [Fact]
    public async Task Sem_token_na_requisicao_nenhum_e_inventado()
    {
        using var servicos = Monta(autorizacao: null);

        await servicos.GetRequiredService<IAiService>().AskAI("Resuma as vendas.");

        Assert.Null(_aiApi.Autorizacao);
    }

    [Fact]
    public void A_chamada_desiste_antes_do_corte_de_90_segundos_do_gateway()
    {
        using var servicos = Monta();

        // O nome do cliente tipado é o da interface.
        var cliente = servicos.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IAiService));

        Assert.Equal(new Uri("http://aiapi:8080"), cliente.BaseAddress);
        Assert.Equal(TimeSpan.FromSeconds(60), cliente.Timeout);
    }

    [Fact]
    public async Task Recusa_da_aiapi_vira_erro_com_o_motivo_e_nao_resposta()
    {
        _aiApi.Status = HttpStatusCode.BadRequest;
        _aiApi.Resposta = "O serviço de IA está fora do ar.";
        using var servicos = Monta();

        var erro = await Assert.ThrowsAsync<HttpRequestException>(() => servicos.GetRequiredService<IAiService>().AskAI("Resuma as vendas."));

        Assert.Equal(HttpStatusCode.BadRequest, erro.StatusCode);
        Assert.Contains("O serviço de IA está fora do ar.", erro.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("aiapi:8080")]
    public void Sem_o_endereco_da_aiapi_o_servico_nao_sobe(string url)
    {
        var erro = Assert.Throws<InvalidOperationException>(() => Monta(url));

        Assert.Contains("ServiceUrls:AIAPI", erro.Message);
    }

    private sealed class AiApiFalsa : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public string Resposta { get; set; } = "O capacete foi o mais vendido.";

        public HttpMethod Metodo { get; private set; }

        public string Url { get; private set; }

        public string Autorizacao { get; private set; }

        public string Corpo { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Metodo = request.Method;
            Url = request.RequestUri.ToString();
            Autorizacao = request.Headers.Authorization?.ToString();
            Corpo = await request.Content.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(Status) { Content = new StringContent(Resposta) };
        }
    }
}
