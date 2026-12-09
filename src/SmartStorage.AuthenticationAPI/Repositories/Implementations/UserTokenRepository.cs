using Microsoft.EntityFrameworkCore;
using SmartStorage_API.Model.Context;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Repositories.Implementations
{
    public class UserTokenRepository(SmartStorageContext context) : IUserTokenRepository
    {
        private readonly SmartStorageContext _context = context;

        public UserToken CreateNewUserToken(UserToken token)
        {
            _context.UserTokens.Add(token);
            _context.SaveChanges();
            return token;
        }

        public UserToken? FindUserTokenByHash(string hash)
        {
            return _context.UserTokens.AsNoTracking().SingleOrDefault(t => t.UtkHash == hash);
        }

        // Um UPDATE só, condicionado a ainda não ter sido usado: de dois cliques no mesmo link ao
        // mesmo tempo, só um muda a linha, e o outro recebe falso.
        public bool MarkUserTokenUsed(long tokenId, DateTime usedAt)
        {
            return _context.UserTokens
                .Where(t => t.UtkId == tokenId && t.UtkUsedAt == null)
                .ExecuteUpdate(s => s.SetProperty(t => t.UtkUsedAt, usedAt)) == 1;
        }
    }
}
