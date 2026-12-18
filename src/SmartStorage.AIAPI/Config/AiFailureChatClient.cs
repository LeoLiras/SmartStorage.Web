using Google.GenAI;
using Microsoft.Extensions.AI;
using SmartStorage.Shared.Validation;
using System.Net;

namespace SmartStorage.AIAPI.Config
{
    /// <summary>
    /// Troca a falha conhecida do provedor por uma mensagem que diz a causa, e deixa o detalhe no
    /// log. A desconhecida segue adiante e vira o 500 genérico do ApiExceptionHandler.
    /// </summary>
    public class AiFailureChatClient : DelegatingChatClient
    {
        public const string OfflineMessage = "O serviço de IA está fora do ar.";

        public const string ModelMissingMessage = "O modelo de IA não foi baixado.";

        public const string GeminiKeyMessage = "A chave do Gemini não está configurada ou é inválida.";

        public const string GeminiQuotaMessage = "O limite de uso do Gemini foi atingido. Tente mais tarde.";

        private readonly ILogger<AiFailureChatClient> _logger;

        public AiFailureChatClient(IChatClient innerClient, ILogger<AiFailureChatClient> logger) : base(innerClient)
        {
            _logger = logger;
        }

        public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions options = null, CancellationToken cancellationToken = default)
        {
            try
            {
                return await base.GetResponseAsync(messages, options, cancellationToken);
            }
            catch (HttpRequestException ex) when (MessageFor(ex) is { } message)
            {
                // O ApiExceptionHandler não loga BusinessException, então o detalhe se perderia.
                _logger.LogError(ex, "Falha no provedor de IA");

                throw new BusinessException(message, ex);
            }
        }

        // Os erros do Gemini herdam de HttpRequestException, mas com um StatusCode próprio que esconde
        // o da base, sempre nulo neles: precisam vir antes, senão pareceriam falha de conexão.
        private static string MessageFor(HttpRequestException ex) => ex switch
        {
            ClientError { StatusCode: 401 or 403 } => GeminiKeyMessage,
            ClientError { StatusCode: 400 } when ex.Message.Contains("API_KEY_INVALID") => GeminiKeyMessage,
            ClientError { StatusCode: 429 } => GeminiQuotaMessage,
            ServerError { StatusCode: 502 or 503 or 504 } => OfflineMessage,
            ClientError or ServerError => null,
            { StatusCode: null or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout } => OfflineMessage,
            // O Ollama responde 404 quando o modelo não está no volume.
            { StatusCode: HttpStatusCode.NotFound } => ModelMissingMessage,
            _ => null
        };
    }
}
