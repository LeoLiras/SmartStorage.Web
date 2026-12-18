using Google.GenAI;
using Microsoft.Extensions.AI;
using OllamaSharp;
using SmartStorage.Shared.Validation;

namespace SmartStorage.AIAPI.Config
{
    public static class AiProviderExtensions
    {
        private const string GeminiModel = "gemini-2.5-flash";

        public static IServiceCollection AddAiProvider(this IServiceCollection services, IConfiguration configuration)
        {
            var provider = configuration["AI:Provider"];

            if (string.IsNullOrWhiteSpace(provider) || provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
                services.AddSingleton(sp => WithFailureMessages(sp, CreateGemini()));
            else if (provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase))
            {
                // Fora do lambda, para a configuração errada derrubar o startup.
                var ollama = CreateOllama(configuration);
                services.AddSingleton(sp => WithFailureMessages(sp, ollama));
            }
            else
                throw new InvalidOperationException($"AI:Provider inválido: \"{provider}\". Use Gemini ou Ollama.");

            // O cliente do Gemini falha ao ser criado sem a chave, que é opcional. Com o Lazy a falha só
            // aparece na pergunta à IA: sem ele, o controller nem nasceria para recusar a pergunta vazia.
            services.AddSingleton(sp => new Lazy<IChatClient>(sp.GetRequiredService<IChatClient>));

            return services;
        }

        private static IChatClient WithFailureMessages(IServiceProvider services, IChatClient client)
            => new AiFailureChatClient(client, services.GetRequiredService<ILogger<AiFailureChatClient>>());

        private static IChatClient CreateGemini()
        {
            var key = Environment.GetEnvironmentVariable("GOOGLE_API_KEY");

            if (string.IsNullOrWhiteSpace(key))
                throw new BusinessException(AiFailureChatClient.GeminiKeyMessage);

            return new Client(apiKey: key).AsIChatClient(GeminiModel);
        }

        private static IChatClient CreateOllama(IConfiguration configuration)
        {
            var url = configuration["AI:Ollama:Url"];
            var model = configuration["AI:Ollama:Model"];

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                throw new InvalidOperationException("AI:Ollama:Url não configurada ou inválida.");

            if (string.IsNullOrWhiteSpace(model))
                throw new InvalidOperationException("AI:Ollama:Model não configurado.");

            return new OllamaApiClient(uri, model);
        }
    }
}
