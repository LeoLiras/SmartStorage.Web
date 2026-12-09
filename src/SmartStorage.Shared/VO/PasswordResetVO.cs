using SmartStorage.MessageBus;

namespace SmartStorage_Shared.VO
{
    /// <summary>
    /// Pede o e-mail com o link de redefinição de senha (RF-39).
    /// </summary>
    public class PasswordResetVO : BaseMessage
    {
        public const string QueueName = "passwordresetqueue";

        public string FullName { get; set; }

        public string Email { get; set; }

        public string Link { get; set; }
    }
}
