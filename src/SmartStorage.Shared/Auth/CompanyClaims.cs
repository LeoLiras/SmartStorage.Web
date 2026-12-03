namespace SmartStorage.Shared.Auth
{
    public static class CompanyClaims
    {
        // Emitidas pela AuthenticationAPI e lidas pelos serviços para filtrar pela empresa;
        // o nome fica aqui pelo mesmo motivo do SessionClaims.
        public const string CompanyId = "company_id";

        public const string CompanyName = "company_name";
    }
}
