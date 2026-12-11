namespace SmartStorage.AuthenticationAPI.Contract.Tools
{
    /// <summary>
    /// Monta os links dos e-mails a partir do Frontend:BaseUrl, nunca do Host da requisição: quem
    /// forjasse o cabeçalho receberia no próprio site o token do link de outra pessoa.
    /// </summary>
    public class FrontendLinks : IFrontendLinks
    {
        public const string ConfirmEmailPath = "user/confirm-email";
        public const string ResetPasswordPath = "user/reset-password";

        private readonly string _baseUrl;

        public FrontendLinks(string baseUrl)
        {
            _baseUrl = Validate(baseUrl).AbsoluteUri.TrimEnd('/');
        }

        public string ConfirmEmail(string token) => Build(ConfirmEmailPath, token);

        public string ResetPassword(string token) => Build(ResetPasswordPath, token);

        private string Build(string path, string token) =>
            $"{_baseUrl}/{path}?token={Uri.EscapeDataString(token)}";

        // Lança no startup, como o TokenConfigurations:Secret: sem o endereço, todo link sairia quebrado.
        private static Uri Validate(string baseUrl)
        {
            if (string.IsNullOrWhiteSpace(baseUrl))
                throw new InvalidOperationException(
                    "Frontend:BaseUrl não configurado. Defina o endereço do Blazor na configuração " +
                    "ou pela variável de ambiente Frontend__BaseUrl.");

            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                throw new InvalidOperationException("Frontend:BaseUrl precisa ser um endereço absoluto http ou https.");

            return uri;
        }
    }
}
