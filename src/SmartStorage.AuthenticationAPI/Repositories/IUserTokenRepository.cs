using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Repositories
{
    public interface IUserTokenRepository
    {
        UserToken CreateNewUserToken(UserToken token);

        UserToken? FindUserTokenByHash(string hash);

        bool MarkUserTokenUsed(long tokenId, DateTime usedAt);
    }
}
