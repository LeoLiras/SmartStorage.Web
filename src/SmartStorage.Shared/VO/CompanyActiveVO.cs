namespace SmartStorage.Shared.VO
{
    public partial class CompanyActiveVO
    {
        // Anulável pelo mesmo motivo do UserActiveVO: sem o campo no corpo, um bool desativaria a empresa.
        public bool? Active { get; set; }
    }
}
