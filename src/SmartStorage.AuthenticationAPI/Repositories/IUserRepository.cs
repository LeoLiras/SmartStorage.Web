using SmartStorage.AuthenticationAPI.Repositories.GenericRepository;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Repositories
{
    public interface IUserRepository : IRepository<User>

    {
        User FindByUsername(string username);

        User FindByEmail(string email);

        User FindUserTokenOwner(long userId);

        List<User> FindCompanyAdmins(int companyId);

        User FindAdminById(long userId);

        string FindCompanyName(int companyId);

        bool IsCompanyActive(int companyId);

        bool HasStockMovements(long userId);
    }
}
