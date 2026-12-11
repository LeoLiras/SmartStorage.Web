using Microsoft.EntityFrameworkCore;
using SmartStorage.AuthenticationAPI.Repositories.GenericRepository;
using SmartStorage_API.Model.Context;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Repositories.Implementations
{
    public class UserRepository(SmartStorageContext context) : GenericRepository<User>(context), IUserRepository
    {
        // Sem o filtro de empresa: o login e o refresh chegam sem empresa, e o username é único no
        // sistema todo (RN-31), então o cadastro precisa ver o de outra empresa para recusar.
        public User FindByUsername(string username)
        {
            return _context.Users.IgnoreQueryFilters().SingleOrDefault(u => u.Username == username);
        }

        // Sem o filtro de empresa, como o FindByUsername: o link do e-mail é usado sem login, então
        // sem empresa. Só pode ser chamado com o id de um token já consumido (válido, do tipo certo
        // e no prazo), que é o que prova quem é o usuário, como a senha no login.
        public User FindUserTokenOwner(long userId)
        {
            return _context.Users.IgnoreQueryFilters().SingleOrDefault(u => u.Id == userId);
        }

        public string FindCompanyName(int companyId)
        {
            return _context.Companies.Where(c => c.ComId == companyId).Select(c => c.ComName).Single();
        }

        public bool IsCompanyActive(int companyId)
        {
            return _context.Companies.Any(c => c.ComId == companyId && c.ComActive);
        }

        public bool HasStockMovements(long userId)
        {
            return _context.ProductStockMovements.Any(m => m.PsmUseId == userId);
        }
    }
}
