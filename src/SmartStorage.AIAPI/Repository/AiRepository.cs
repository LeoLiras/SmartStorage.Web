using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using SmartStorage.AIAPI.Repository.Interfaces;
using SmartStorage_API.Model.Context;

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
            var sales = await _context.Sales.MostRecent().ToListAsync();

            var response = await _chatClient.Value.GetResponseAsync(
                $"{text}\n\nVendas mais recentes, em CSV, líquidas de devolução:\n{SalesContext.ToCsv(sales)}");

            return response.Text;
        }

        #endregion
    }
}
