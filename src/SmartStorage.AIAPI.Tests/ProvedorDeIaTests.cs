using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OllamaSharp;
using SmartStorage.AIAPI.Config;

namespace SmartStorage.AIAPI.Tests;

public class ProvedorDeIaTests : IDisposable
{
    private const string Chave = "GOOGLE_API_KEY";

    private readonly string _chaveAnterior = Environment.GetEnvironmentVariable(Chave);

    public ProvedorDeIaTests() => Environment.SetEnvironmentVariable(Chave, "chave-de-teste");

    public void Dispose() => Environment.SetEnvironmentVariable(Chave, _chaveAnterior);

    private static ServiceProvider Monta(string provedor, string url = "http://ollama:11434", string modelo = "qwen3:4b")
    {
        var configuracao = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string>
            {
                ["AI:Provider"] = provedor,
                ["AI:Ollama:Url"] = url,
                ["AI:Ollama:Model"] = modelo,
            })
            .Build();

        return new ServiceCollection().AddAiProvider(configuracao).BuildServiceProvider();
    }

    private static ChatClientMetadata Dados(IChatClient cliente) => cliente.GetService<ChatClientMetadata>();

    [Theory]
    [InlineData("Gemini")]
    [InlineData("gemini")]
    [InlineData("")]
    [InlineData(null)]
    public void Gemini_e_o_escolhido_e_tambem_o_padrao(string provedor)
    {
        using var servicos = Monta(provedor);

        var cliente = servicos.GetRequiredService<Lazy<IChatClient>>().Value;

        Assert.IsNotType<OllamaApiClient>(cliente);
        Assert.Equal("gemini-2.5-flash", Dados(cliente).DefaultModelId);
    }

    [Theory]
    [InlineData("Ollama")]
    [InlineData("ollama")]
    public void Ollama_usa_a_url_e_o_modelo_da_configuracao(string provedor)
    {
        using var servicos = Monta(provedor);

        var cliente = servicos.GetRequiredService<Lazy<IChatClient>>().Value;

        Assert.IsType<OllamaApiClient>(cliente);
        Assert.Equal("qwen3:4b", Dados(cliente).DefaultModelId);
        Assert.Equal(new Uri("http://ollama:11434"), Dados(cliente).ProviderUri);
    }

    [Fact]
    public void Provedor_desconhecido_derruba_o_startup()
    {
        var erro = Assert.Throws<InvalidOperationException>(() => Monta("OpenAI"));

        Assert.Contains("AI:Provider", erro.Message);
    }

    [Theory]
    [InlineData("", "qwen3:4b", "AI:Ollama:Url")]
    [InlineData("ollama:11434", "qwen3:4b", "AI:Ollama:Url")]
    [InlineData("http://ollama:11434", "", "AI:Ollama:Model")]
    public void Ollama_sem_url_ou_modelo_derruba_o_startup(string url, string modelo, string chave)
    {
        var erro = Assert.Throws<InvalidOperationException>(() => Monta("Ollama", url, modelo));

        Assert.Contains(chave, erro.Message);
    }

    // A chave é opcional: sem ela o serviço sobe, e só a pergunta à IA falha.
    [Fact]
    public void Gemini_sem_chave_so_falha_quando_a_ia_e_usada()
    {
        Environment.SetEnvironmentVariable(Chave, null);

        using var servicos = Monta("Gemini");
        var cliente = servicos.GetRequiredService<Lazy<IChatClient>>();

        Assert.Throws<ArgumentException>(() => cliente.Value);
    }
}
