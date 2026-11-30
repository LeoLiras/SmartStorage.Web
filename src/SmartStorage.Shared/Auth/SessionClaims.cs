namespace SmartStorage.Shared.Auth
{
    public static class SessionClaims
    {
        // Quem emite o token (AuthenticationAPI) e quem confere a sessão (SmartStorage.Configurations)
        // estão em projetos diferentes; o nome fica aqui para os dois não divergirem.
        public const string SessionStamp = "session_stamp";
    }
}
