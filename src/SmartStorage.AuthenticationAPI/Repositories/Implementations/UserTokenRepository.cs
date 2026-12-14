using Microsoft.EntityFrameworkCore;
using SmartStorage.Shared.Enum;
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

        // Marca como usados, em vez de apagar, os links do mesmo tipo ainda abertos: o link
        // anterior para de valer, e o histórico de envios fica.
        public void InvalidateUserTokens(long userId, TipoTokenUsuario type, DateTime at)
        {
            _context.UserTokens
                .Where(t => t.UtkUseId == userId && t.UtkType == type && t.UtkUsedAt == null)
                .ExecuteUpdate(s => s.SetProperty(t => t.UtkUsedAt, at));
        }

        // Todos os tipos: cada token gerado é um e-mail enviado ao usuário.
        public int CountUserTokensSince(long userId, DateTime since)
        {
            return _context.UserTokens.Count(t => t.UtkUseId == userId && t.UtkCreatedAt > since);
        }
    }
}
