using SmartStorage.ReportsAPI.Services.IServices;
using SmartStorage.Shared.VO.AiService;

namespace SmartStorage.ReportsAPI.Services
{
    /// <summary>
    /// Pergunta à AIAPI, e não direto ao provedor, para a integração com a IA ficar num ponto só (D-44).
    /// Recusa e prazo esgotado viram exceção; quem chama decide o que fazer sem a resposta.
    /// </summary>
    public class AiService : IAiService
    {
        #region Propriedades

        private const string AnalyseSalesPath = "api/storage/ai/v1/analyse-sales";

        private readonly HttpClient _client;

        private readonly IHttpContextAccessor _httpContextAccessor;

        #endregion

        #region Construtores

        public AiService(HttpClient client, IHttpContextAccessor httpContextAccessor)
        {
            _client = client;
            _httpContextAccessor = httpContextAccessor;
        }

        #endregion

        #region Métodos

        public async Task<string> AskAI(string question)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, AnalyseSalesPath)
            {
                Content = JsonContent.Create(new AiRequest { aiQuestion = question })
            };

            // O token do usuário, e não um do serviço: é dele que a AIAPI tira a empresa das vendas.
            var authorization = _httpContextAccessor.HttpContext?.Request.Headers.Authorization.ToString();

            if (!string.IsNullOrEmpty(authorization))
                request.Headers.TryAddWithoutValidation("Authorization", authorization);

            using var response = await _client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"A AIAPI respondeu {(int)response.StatusCode}: {text}", null, response.StatusCode);

            return text;
        }

        #endregion
    }
}
