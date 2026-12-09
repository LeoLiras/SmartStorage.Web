using SmartStorage.MessageBus;

namespace SmartStorage_Shared.VO
{
    /// <summary>
    /// Pede o e-mail com o link de confirmação do endereço (RF-38). Vai para o endereço a
    /// confirmar, que no caso de troca ainda não é o do usuário.
    /// </summary>
    public class EmailConfirmationVO : BaseMessage
    {
        public const string QueueName = "emailconfirmationqueue";

        public string FullName { get; set; }

        public string Email { get; set; }

        public string Link { get; set; }
    }
}
