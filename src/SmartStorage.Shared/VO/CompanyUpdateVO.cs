namespace SmartStorage.Shared.VO
{
    // Sem atributos de validação: eles responderiam ProblemDetails, e a recusa sai em texto puro (D-16).
    public partial class CompanyUpdateVO
    {
        public string Name { get; set; }

        public string Cnpj { get; set; }
    }
}
