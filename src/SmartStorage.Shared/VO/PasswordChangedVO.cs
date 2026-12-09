using SmartStorage.MessageBus;

namespace SmartStorage_Shared.VO
{
    /// <summary>
    /// Avisa por e-mail que a senha foi alterada (RF-40), para quem não pediu a troca saber.
    /// </summary>
    public class PasswordChangedVO : BaseMessage
    {
        public const string QueueName = "passwordchangedqueue";

        public string FullName { get; set; }

        public string Email { get; set; }

        public DateTime ChangedAt { get; set; }
    }
}
