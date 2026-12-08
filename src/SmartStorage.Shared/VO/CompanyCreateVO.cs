namespace SmartStorage.Shared.VO
{
    // A empresa nasce com o primeiro administrador, senão ninguém entraria nela.
    public partial class CompanyCreateVO : CompanyUpdateVO
    {
        public CompanyAdminVO Admin { get; set; }
    }
}
