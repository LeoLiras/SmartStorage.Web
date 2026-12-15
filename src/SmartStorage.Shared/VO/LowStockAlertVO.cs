using SmartStorage.MessageBus;

namespace SmartStorage_Shared.VO
{
    public class LowStockAlertVO : BaseMessage
    {
        public const string QueueName = "lowstockemailqueue";

        // Quem consome a fila não tem token, então a empresa vai na mensagem.
        public int CompanyId { get; set; }

        public string CompanyName { get; set; }

        public int ProductId { get; set; }

        public string ProductName { get; set; }

        public int MinimumStock { get; set; }

        public int TotalQntd { get; set; }

        public int WarehouseQntd { get; set; }

        public int ShelvesQntd { get; set; }

        public string Origin { get; set; }

        // E-mails dos administradores da empresa, decididos por quem publica (RF-48, D-40).
        public List<string> Recipients { get; set; } = new();
    }
}
