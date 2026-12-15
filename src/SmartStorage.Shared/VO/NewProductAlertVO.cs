using SmartStorage.MessageBus;

namespace SmartStorage_Shared.VO
{
    /// <summary>
    /// Avisa por e-mail que um produto foi cadastrado (RF-48). Mensagem própria, e não o ProductVO,
    /// porque ele é o corpo que a API devolve, e os destinatários não podem sair nele.
    /// </summary>
    public class NewProductAlertVO : BaseMessage
    {
        public const string QueueName = "newproductemailqueue";

        public string Name { get; set; }

        public string Descricao { get; set; }

        public int Qntd { get; set; }

        // Quem consome a fila não tem token, então quem publica decide quem recebe (D-40).
        public List<string> Recipients { get; set; } = new();
    }
}
