using MailKit.Net.Smtp;
using Microsoft.Extensions.Options;
using MimeKit;
using SmartStorage.EmailAPI.Config;
using SmartStorage.EmailAPI.Repository.Interfaces;

namespace SmartStorage.EmailAPI.Repository
{
    public class SmtpSender : ISmtpSender
    {
        #region Properties

        private readonly EmailSettings _settings;

        #endregion

        #region Constructors

        public SmtpSender(IOptions<EmailSettings> options)
        {
            _settings = options.Value;
        }

        #endregion

        #region Methods

        public async Task SendAsync(MimeMessage message)
        {
            using var client = new SmtpClient();

            // StartTlsWhenAvailable, e não StartTls, porque o Mailpit do compose não tem certificado
            // e não oferece STARTTLS; o SMTP real oferece, e a conexão segue cifrada.
            await client.ConnectAsync(_settings.Provedor, _settings.Porta, MailKit.Security.SecureSocketOptions.StartTlsWhenAvailable);
            await client.AuthenticateAsync(_settings.Username, _settings.Password);
            await client.SendAsync(message);
            await client.DisconnectAsync(true);
        }

        #endregion
    }
}
