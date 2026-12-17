using Microsoft.Extensions.AI;
using SmartStorage.AIAPI.Repository.Interfaces;
using SmartStorage_API.Model.Context;
using System.Text.Json;

namespace SmartStorage.AIAPI.Repository
{
    public class AiRepository : IAiRepository
    {
        #region Propriedades

        private readonly SmartStorageContext _context;

        private readonly Lazy<IChatClient> _chatClient;

        #endregion

        #region Construtores

        public AiRepository(SmartStorageContext context, Lazy<IChatClient> chatClient)
        {
            _context = context;
            _chatClient = chatClient;
        }

        #endregion

        #region Métodos

        public async Task<string> CallAISales(string text)
        {
            var salesToPrompt = _context.Sales.OrderByDescending(s => s.SalDateSale).Take(10);
            var json = JsonSerializer.Serialize(salesToPrompt);

            var response = await _chatClient.Value.GetResponseAsync($"{text}: {json}");

            return response.Text;
        }

        #endregion
    }
}
