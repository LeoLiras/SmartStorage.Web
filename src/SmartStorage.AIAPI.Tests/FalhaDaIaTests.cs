using Google.GenAI;
using Google.GenAI.Types;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OllamaSharp;
using SmartStorage.AIAPI.Config;
using SmartStorage.Shared.Validation;

namespace SmartStorage.AIAPI.Tests;

// Com os clientes de verdade contra um servidor local: o tipo da exceção de cada falha é detalhe dos
// pacotes, e uma versão nova pode trocá-lo sem quebrar a compilação.
public class FalhaDaIaTests
{
    private const string ForaDoAr = "O serviço de IA está fora do ar.";
    private const string SemModelo = "O modelo de IA não foi baixado.";
    private const string Chave = "A chave do Gemini não está configurada ou é inválida.";
    private const string Limite = "O limite de uso do Gemini foi atingido. Tente mais tarde.";

    private readonly LogFalso _log = new();

    private Task Pergunta(string provedor, string url)
    {
        var cliente = provedor == "Ollama"
            ? new OllamaApiClient(url, "qwen3:4b")
            : new Client(apiKey: "chave-de-teste", httpOptions: new HttpOptions { BaseUrl = url }).AsIChatClient("gemini-2.5-flash");

        return new AiFailureChatClient(cliente, _log).GetResponseAsync("Como foram as vendas?");
    }

    [Theory]
    [InlineData("Ollama")]
    [InlineData("Gemini")]
    public async Task Provedor_fora_do_ar_diz_a_causa_e_deixa_o_detalhe_no_log(string provedor)
    {
        // Sobe e derruba, para a porta ser uma em que ninguém escuta.
        string url;
        await using (var servidor = await Sobe(200, "{}"))
            url = servidor.Urls.Single();

        var erro = await Assert.ThrowsAsync<BusinessException>(() => Pergunta(provedor, url));

        Assert.Equal(ForaDoAr, erro.Message);
        Assert.IsAssignableFrom<HttpRequestException>(Assert.Single(_log.Erros));
    }

    [Theory]
    [InlineData("Ollama", 404, """{"error":"model 'qwen3:4b' not found"}""", SemModelo)]
    [InlineData("Ollama", 503, """{"error":"server busy"}""", ForaDoAr)]
    [InlineData("Gemini", 400, """{"error":{"code":400,"message":"API key not valid.","status":"INVALID_ARGUMENT","details":[{"reason":"API_KEY_INVALID"}]}}""", Chave)]
    [InlineData("Gemini", 403, """{"error":{"code":403,"message":"denied","status":"PERMISSION_DENIED"}}""", Chave)]
    [InlineData("Gemini", 429, """{"error":{"code":429,"message":"quota","status":"RESOURCE_EXHAUSTED"}}""", Limite)]
    [InlineData("Gemini", 503, """{"error":{"code":503,"message":"overloaded","status":"UNAVAILABLE"}}""", ForaDoAr)]
    public async Task Resposta_de_erro_conhecida_diz_a_causa(string provedor, int status, string json, string mensagem)
    {
        await using var servidor = await Sobe(status, json);

        var erro = await Assert.ThrowsAsync<BusinessException>(() => Pergunta(provedor, servidor.Urls.Single()));

        Assert.Equal(mensagem, erro.Message);
        Assert.Single(_log.Erros);
    }

    // Sem tradução, o ApiExceptionHandler responde o 500 genérico e loga.
    [Theory]
    [InlineData("Ollama", 500, """{"error":"llama runner process has terminated"}""")]
    [InlineData("Gemini", 500, """{"error":{"code":500,"message":"internal","status":"INTERNAL"}}""")]
    [InlineData("Gemini", 404, """{"error":{"code":404,"message":"model not found","status":"NOT_FOUND"}}""")]
    [InlineData("Gemini", 400, """{"error":{"code":400,"message":"bad request","status":"INVALID_ARGUMENT"}}""")]
    public async Task Erro_desconhecido_segue_como_veio(string provedor, int status, string json)
    {
        await using var servidor = await Sobe(status, json);

        await Assert.ThrowsAnyAsync<HttpRequestException>(() => Pergunta(provedor, servidor.Urls.Single()));

        Assert.Empty(_log.Erros);
    }

    private static async Task<WebApplication> Sobe(int status, string json)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var app = builder.Build();
        app.Run(contexto =>
        {
            contexto.Response.StatusCode = status;
            contexto.Response.ContentType = "application/json";
            return contexto.Response.WriteAsync(json + "\n");
        });

        await app.StartAsync();

        return app;
    }

    private sealed class LogFalso : ILogger<AiFailureChatClient>
    {
        public List<Exception> Erros { get; } = new();

        public IDisposable BeginScope<TState>(TState state) => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            if (logLevel == LogLevel.Error)
                Erros.Add(exception);
        }
    }
}
