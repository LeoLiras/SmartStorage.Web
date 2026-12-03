namespace SmartStorage.Shared.Auth
{
    // A empresa de quem faz a requisição, sempre lida do token e nunca do corpo (RN-32). Mora no
    // Shared porque quem a consome é o SmartStorageContext, que não enxerga o Configurations.
    public interface ICompanyContext
    {
        // Nulo fora de uma requisição autenticada, como no login.
        int? CompanyId { get; }
    }
}
