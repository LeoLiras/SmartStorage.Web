using System.Net.Mail;

namespace SmartStorage.Shared.Validation
{
    /// <summary>
    /// O e-mail do usuário (RF-38). No Shared, como a PasswordPolicy, para o Blazor repetir a
    /// mesma regra; quem recusa é a API.
    /// </summary>
    public static class EmailPolicy
    {
        public const int MaxLength = 254;

        public const string RequiredMessage = "O e-mail é obrigatório.";

        public const string InvalidMessage = "Informe um e-mail válido.";

        /// <returns>O motivo da recusa, ou null quando o e-mail é aceito.</returns>
        public static string Validate(string email)
        {
            if (string.IsNullOrWhiteSpace(email))
                return RequiredMessage;

            var trimmed = email.Trim();

            // O MailAddress aceita "Nome <a@b.com>"; comparar o endereço lido com o texto recusa
            // tudo o que não for só o endereço.
            if (trimmed.Length > MaxLength || !MailAddress.TryCreate(trimmed, out var address) || address.Address != trimmed)
                return InvalidMessage;

            return null;
        }
    }
}
