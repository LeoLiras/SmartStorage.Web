using Microsoft.EntityFrameworkCore;
using SmartStorage_API.Model.Context;

namespace SmartStorage.Configurations.Config
{
    public record UserSessionState(bool Active, Guid SessionStamp, bool CompanyActive);

    public interface IUserSessionStore
    {
        Task<UserSessionState> FindAsync(string username, CancellationToken cancellationToken);
    }

    public class UserSessionStore : IUserSessionStore
    {
        #region Propriedades

        private readonly SmartStorageContext _context;

        #endregion

        #region Construtores

        public UserSessionStore(SmartStorageContext context)
        {
            _context = context;
        }

        #endregion

        #region Métodos

        // Roda em toda requisição autenticada dos cinco serviços: uma consulta só, pelo índice
        // único do username e sem rastreamento (D-29). Sem o filtro de empresa, porque a checagem
        // roda antes de o token virar o usuário da requisição, quando ainda não há empresa.
        public Task<UserSessionState> FindAsync(string username, CancellationToken cancellationToken)
            => _context.Users
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(u => u.Username == username)
                .Select(u => new UserSessionState(
                    u.UseActive,
                    u.UseSessionStamp,
                    _context.Companies.Any(c => c.ComId == u.UseComId && c.ComActive)))
                .SingleOrDefaultAsync(cancellationToken);

        #endregion
    }
}
