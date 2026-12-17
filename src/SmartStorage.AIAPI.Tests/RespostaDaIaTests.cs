using Google.GenAI;
using Google.GenAI.Types;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OllamaSharp;

namespace SmartStorage.AIAPI.Tests;

// Os pacotes do Gemini e do Ollama dividem o Microsoft.Extensions.AI.Abstractions, e uma versão
// incompatível compila e cria os clientes: só falha ao ler a resposta. Por isso o servidor local.
public class RespostaDaIaTests
{
    [Fact]
    public async Task Cliente_do_gemini_le_a_resposta()
    {
        await using var servidor = await Sobe("""{"candidates":[{"content":{"role":"model","parts":[{"text":"Olá do Gemini"}]},"finishReason":"STOP"}]}""");
        using var cliente = new Client(apiKey: "chave-de-teste", httpOptions: new HttpOptions { BaseUrl = servidor.Urls.Single() })
            .AsIChatClient("gemini-2.5-flash");

        var resposta = await cliente.GetResponseAsync("Como foram as vendas?");

        Assert.Equal("Olá do Gemini", resposta.Text);
    }

    [Fact]
    public async Task Cliente_do_ollama_le_a_resposta()
    {
        await using var servidor = await Sobe("""{"model":"qwen3:4b","created_at":"2026-01-01T00:00:00Z","message":{"role":"assistant","content":"Olá do Ollama"},"done":true,"done_reason":"stop"}""");
        using IChatClient cliente = new OllamaApiClient(servidor.Urls.Single(), "qwen3:4b");

        var resposta = await cliente.GetResponseAsync("Como foram as vendas?");

        Assert.Equal("Olá do Ollama", resposta.Text);
    }

    private static async Task<WebApplication> Sobe(string json)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var app = builder.Build();
        app.Run(contexto =>
        {
            contexto.Response.ContentType = "application/json";
            return contexto.Response.WriteAsync(json + "\n");
        });

        await app.StartAsync();

        return app;
    }
}
