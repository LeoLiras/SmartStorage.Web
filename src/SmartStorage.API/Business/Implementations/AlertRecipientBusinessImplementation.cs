using SmartStorage.Shared.Enum;
using SmartStorage_API.Model.Context;
using SmartStorage_Shared.Model;

namespace SmartStorage_API.Service.Implementations
{
    public class AlertRecipientBusinessImplementation : IAlertRecipientBusiness
    {
        #region Propriedades

        private readonly SmartStorageContext _context;

        #endregion

        #region Construtores

        public AlertRecipientBusinessImplementation(SmartStorageContext context)
        {
            _context = context;
        }

        #endregion

        #region Métodos

        // A empresa é a do token, pelo filtro do contexto, e é a mesma do produto avisado.
        public List<string> FindAlertRecipients()
            => SelectRecipients(_context.Users).ToList();

        // O administrador geral fica fora: ele não vê o estoque das empresas, nem o da dele.
        public static IQueryable<string> SelectRecipients(IQueryable<User> users)
            => users
                .Where(u => u.UseType == TipoUsuario.Administrador
                    && u.UseActive
                    && u.UseEmailConfirmed
                    && !string.IsNullOrEmpty(u.UseEmail))
                .OrderBy(u => u.UseEmail)
                .Select(u => u.UseEmail);

        #endregion
    }
}
