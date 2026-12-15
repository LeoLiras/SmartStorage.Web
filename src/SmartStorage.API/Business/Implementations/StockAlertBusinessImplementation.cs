using SmartStorage_API.Model.Context;
using SmartStorage.MessageBus;
using SmartStorage_API.Repository.Interfaces;
using SmartStorage_Shared.Model;
using SmartStorage_Shared.VO;

namespace SmartStorage_API.Service.Implementations
{
    public class StockAlertBusinessImplementation : IStockAlertBusiness
    {
        #region Propriedades

        private readonly SmartStorageContext _context;

        private readonly IProductStockMovementRepository _movementRepository;

        private readonly IAlertRecipientBusiness _alertRecipientBusiness;

        private readonly IRabbitMQMessageSender _messageSender;

        private readonly ILogger<StockAlertBusinessImplementation> _logger;

        #endregion

        #region Construtores

        public StockAlertBusinessImplementation(
            SmartStorageContext context,
            IProductStockMovementRepository movementRepository,
            IAlertRecipientBusiness alertRecipientBusiness,
            IRabbitMQMessageSender messageSender,
            ILogger<StockAlertBusinessImplementation> logger)
        {
            _context = context;
            _movementRepository = movementRepository;
            _alertRecipientBusiness = alertRecipientBusiness;
            _messageSender = messageSender;
            _logger = logger;
        }

        #endregion

        #region Métodos

        public void NotifyIfBelowMinimum(int productId, int totalBefore, string origin)
        {
            var product = _context.Products.FirstOrDefault(p => p.ProId == productId);

            if (product is null || product.ProMinimumStock <= 0)
                return;

            var totalAfter = _movementRepository.FindProductTotalBalance(productId);

            if (totalBefore < product.ProMinimumStock || totalAfter >= product.ProMinimumStock)
                return;

            try
            {
                var companyName = _context.Companies
                    .Where(c => c.ComId == product.ProComId)
                    .Select(c => c.ComName)
                    .FirstOrDefault();

                var alert = BuildAlert(product, companyName, totalAfter, origin, _alertRecipientBusiness.FindAlertRecipients());

                PublishAlert(alert);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha ao publicar o alerta de estoque mínimo do produto {ProductId}.", product.ProId);
            }
        }

        public void PublishAlert(LowStockAlertVO alert)
        {
            // Sem destinatário, o envio falharia na EmailAPI e a mensagem ficaria parada na fila.
            if (alert.Recipients.Count == 0)
            {
                _logger.LogWarning("Alerta de estoque mínimo não publicado para o produto {ProductId}: a empresa {CompanyId} não tem administrador ativo com e-mail confirmado.",
                    alert.ProductId, alert.CompanyId);
                return;
            }

            _messageSender.SendMessage(alert, LowStockAlertVO.QueueName);

            _logger.LogInformation("Alerta de estoque mínimo publicado para o produto {ProductId}: total {Total}, mínimo {Minimum}, origem {Origin}, empresa {CompanyId}.",
                alert.ProductId, alert.TotalQntd, alert.MinimumStock, alert.Origin, alert.CompanyId);
        }

        public static LowStockAlertVO BuildAlert(Product product, string companyName, int totalQntd, string origin, List<string> recipients)
            => new()
            {
                CompanyId = product.ProComId,
                CompanyName = companyName,
                ProductId = product.ProId,
                ProductName = product.ProName,
                MinimumStock = product.ProMinimumStock,
                TotalQntd = totalQntd,
                WarehouseQntd = product.ProQntd,
                ShelvesQntd = totalQntd - product.ProQntd,
                Origin = origin,
                Recipients = recipients,
            };

        #endregion
    }
}
