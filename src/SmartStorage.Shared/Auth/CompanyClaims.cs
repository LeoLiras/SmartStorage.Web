namespace SmartStorage.Shared.Auth
{
    public static class CompanyClaims
    {
        // Emitidas pela AuthenticationAPI e lidas pelos serviços para filtrar pela empresa;
        // o nome fica aqui pelo mesmo motivo do SessionClaims.
        public const string CompanyId = "company_id";

        public const string CompanyName = "company_name";

        public static bool TryParseCompanyId(string value, out int companyId)
            => int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out companyId)
               && companyId > 0;
    }
}
