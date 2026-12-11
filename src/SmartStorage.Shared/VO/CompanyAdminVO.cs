namespace SmartStorage.Shared.VO
{
    // Sem tipo: quem nasce com a empresa é sempre Administrador dela.
    public partial class CompanyAdminVO
    {
        public string Username { get; set; }

        public string FullName { get; set; }

        public string Password { get; set; }

        public string Email { get; set; }
    }
}
