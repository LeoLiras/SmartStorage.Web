using MimeKit;

namespace SmartStorage.EmailAPI.Repository.Interfaces
{
    /// <summary>
    /// Só a conexão SMTP, separada da montagem das mensagens para os testes conferirem
    /// destinatário e corpo sem servidor de e-mail.
    /// </summary>
    public interface ISmtpSender
    {
        Task SendAsync(MimeMessage message);
    }
}
