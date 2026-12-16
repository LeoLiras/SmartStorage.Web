using SmartStorage.Shared.VO;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Services
{
    public interface IUserAuthService
    {
        User FindByUsername(string username);
        string FindCompanyName(int companyId);
        bool IsCompanyActive(int companyId);
        User FindUserById(int userId);
        List<User> FindAllUsers();
        User Create(AccountCredentialsVO dto);
        bool RevokeToken(string username);
        User Update(User user);
        User UpdateUser(long userId, UserUpdateVO data);
        User UpdateMyAccount(string username, MyAccountUpdateVO data);
        User SetPassword(long userId, string requesterUsername, bool byGeneralAdmin, UserPasswordVO data);
        User SetActive(long userId, string requesterUsername, bool byGeneralAdmin, UserActiveVO data);

        void DeleteUser(int userId);
    }
}
