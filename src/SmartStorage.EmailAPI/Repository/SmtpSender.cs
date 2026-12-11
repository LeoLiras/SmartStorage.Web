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

            await client.ConnectAsync(_settings.Provedor, _settings.Porta, MailKit.Security.SecureSocketOptions.StartTls);
            await client.AuthenticateAsync(_settings.Username, _settings.Password);
            await client.SendAsync(message);
            await client.DisconnectAsync(true);
        }

        #endregion
    }
}
