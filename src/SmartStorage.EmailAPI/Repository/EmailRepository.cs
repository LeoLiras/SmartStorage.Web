using System.Globalization;
using System.Net;
using Microsoft.Extensions.Options;
using MimeKit;
using SmartStorage.EmailAPI.Config;
using SmartStorage.EmailAPI.Repository.Interfaces;
using SmartStorage_Shared.VO;

namespace SmartStorage.EmailAPI.Repository
{
    public class EmailRepository : IEmailRepository
    {
        #region Properties

        private static readonly CultureInfo PtBr = new("pt-BR");

        private readonly ISmtpSender _sender;

        public string Username { get; private set; }

        #endregion

        #region Constructros

        public EmailRepository(IOptions<EmailSettings> options, ISmtpSender sender)
        {
            Username = options.Value.Username;
            _sender = sender;
        }

        #endregion

        #region Methods

        public async Task NewProductEmail(NewProductAlertVO alert)
        {
            var subject = $"Novo Produto Cadastrado";

            var body = "Prezado, um novo produto foi cadastrado no estoque, seguem os dados:\n\n" +
                $"Produto: {alert.Name}\n" +
                $"Descrição: {alert.Descricao}\n" +
                $"Quantidade: {alert.Qntd}\n\n" +
                $"Por favor, realize a conferência.\n\n" +
                $"Atenciosamente.";

            await SendAsync(alert.Recipients, subject, new TextPart("plain") { Text = body });
        }

        public async Task LowStockEmail(LowStockAlertVO alert)
        {
            var subject = $"Estoque abaixo do mínimo: {alert.ProductName}";

            var body = "Prezado, o estoque de um produto ficou abaixo do mínimo definido:\n\n" +
                $"Empresa: {alert.CompanyName}\n" +
                $"Produto: {alert.ProductName}\n" +
                $"Estoque total: {alert.TotalQntd}\n" +
                $"Depósito: {alert.WarehouseQntd} · Prateleiras: {alert.ShelvesQntd}\n" +
                $"Estoque mínimo: {alert.MinimumStock}\n" +
                $"Movimentação que disparou o aviso: {alert.Origin}\n\n" +
                $"Por favor, providencie a reposição.\n\n" +
                $"Atenciosamente.";

            await SendAsync(alert.Recipients, subject, new TextPart("plain") { Text = body });
        }

        // Os prazos repetem os do UserTokenServiceImplementation da AuthenticationAPI (RF-38 e
        // RF-39): a mensagem não leva o vencimento, e o texto só informa o prazo, quem o aplica é
        // a API ao receber o token.
        public async Task EmailConfirmationEmail(EmailConfirmationVO confirmation)
        {
            var body = LinkBody(
                confirmation.FullName,
                "Confirme o seu endereço de e-mail no SmartStorage pelo link abaixo.",
                "Confirmar e-mail",
                confirmation.Link,
                "O link vale por 24 horas e só pode ser usado uma vez.");

            await SendAsync(new MailboxAddress(confirmation.FullName, confirmation.Email), "Confirme o seu e-mail", body);
        }

        public async Task PasswordResetEmail(PasswordResetVO reset)
        {
            var body = LinkBody(
                reset.FullName,
                "Recebemos um pedido para redefinir a sua senha no SmartStorage. Para criar uma senha nova, use o link abaixo.",
                "Redefinir senha",
                reset.Link,
                "O link vale por 30 minutos e só pode ser usado uma vez. Se você não pediu a redefinição, ignore este e-mail: a sua senha continua a mesma.");

            await SendAsync(new MailboxAddress(reset.FullName, reset.Email), "Redefinição de senha", body);
        }

        public async Task PasswordChangedEmail(PasswordChangedVO changed)
        {
            var when = changed.ChangedAt.ToString("dd/MM/yyyy 'às' HH:mm", PtBr);
            var text = $"A senha da sua conta no SmartStorage foi alterada em {when}.";
            var warning = "Se não foi você, procure o administrador do sistema.";

            var builder = new BodyBuilder
            {
                TextBody = $"Olá, {changed.FullName}.\n\n{text}\n\n{warning}\n\nAtenciosamente.",
                HtmlBody = Html(changed.FullName, $"<p>{Encode(text)}</p><p>{Encode(warning)}</p>"),
            };

            await SendAsync(new MailboxAddress(changed.FullName, changed.Email), "Sua senha foi alterada", builder.ToMessageBody());
        }

        // Nome e link vão codificados porque o nome é digitado pelo usuário, e sem codificação
        // viraria marcação no e-mail.
        private static MimeEntity LinkBody(string fullName, string intro, string button, string link, string validity)
        {
            var builder = new BodyBuilder
            {
                TextBody = $"Olá, {fullName}.\n\n{intro}\n\n{link}\n\n{validity}\n\nAtenciosamente.",
                HtmlBody = Html(fullName,
                    $"<p>{Encode(intro)}</p>" +
                    $"<p><a href=\"{Encode(link)}\" style=\"display:inline-block;padding:10px 20px;background:#1976d2;color:#ffffff;text-decoration:none;border-radius:4px\">{Encode(button)}</a></p>" +
                    $"<p>Se o botão não abrir, copie o endereço no navegador:<br>{Encode(link)}</p>" +
                    $"<p>{Encode(validity)}</p>"),
            };

            return builder.ToMessageBody();
        }

        private static string Html(string fullName, string content) =>
            "<!DOCTYPE html><html lang=\"pt-BR\"><body style=\"font-family:Arial,sans-serif;color:#222222\">" +
            $"<p>Olá, {Encode(fullName)}.</p>{content}<p>Atenciosamente.</p></body></html>";

        private static string Encode(string value) => WebUtility.HtmlEncode(value);

        private Task SendAsync(MailboxAddress recipient, string subject, MimeEntity body)
            => SendAsync([recipient], subject, body);

        private Task SendAsync(IEnumerable<string> addresses, string subject, MimeEntity body)
            => SendAsync(addresses.Select(a => new MailboxAddress(string.Empty, a)), subject, body);

        // Um e-mail só para todos: num envio por pessoa, a falha de um repetiria o aviso aos que já
        // receberam quando a fila o entregasse de novo.
        private async Task SendAsync(IEnumerable<MailboxAddress> recipients, string subject, MimeEntity body)
        {
            var message = new MimeMessage();

            message.From.Add(new MailboxAddress("SmartStorage", Username));
            message.To.AddRange(recipients);
            message.Subject = subject;
            message.Body = body;

            await _sender.SendAsync(message);
        }

        #endregion

    }
}
