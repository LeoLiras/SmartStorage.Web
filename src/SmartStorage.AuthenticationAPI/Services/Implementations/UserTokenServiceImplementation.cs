using SmartStorage.AuthenticationAPI.Repositories;
using SmartStorage.Shared.Enum;
using SmartStorage_Shared.Model;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace SmartStorage.AuthenticationAPI.Services.Implementations
{
    public class UserTokenServiceImplementation(IUserTokenRepository repository, TimeProvider clock) : IUserTokenService
    {
        private readonly IUserTokenRepository _repository = repository;

        private readonly TimeProvider _clock = clock;

        public const int TokenBytes = 32;

        public const int MaxEmailsPerHour = 3;

        // RF-38 e RF-39: a confirmação do e-mail vale 24 horas, e a redefinição da senha, 30 minutos.
        public static TimeSpan Validity(TipoTokenUsuario type) => type switch
        {
            TipoTokenUsuario.ConfirmacaoEmail => TimeSpan.FromHours(24),
            TipoTokenUsuario.RedefinicaoSenha => TimeSpan.FromMinutes(30),
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };

        // SHA-256 sem salt basta aqui, ao contrário da senha: o token tem 256 bits aleatórios,
        // então não há dicionário para tentar.
        public static string Hash(string token)
            => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

        public string IssueUserToken(long userId, TipoTokenUsuario type)
        {
            // Base64Url, porque o token vai na query string do link.
            var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));
            var now = Now();

            // Só o link mais recente vale: o reenvio e um pedido novo de redefinição invalidam o anterior.
            _repository.InvalidateUserTokens(userId, type, now);

            _repository.CreateNewUserToken(new UserToken
            {
                UtkUseId = userId,
                UtkType = type,
                UtkHash = Hash(token),
                UtkCreatedAt = now,
                UtkExpiresAt = now + Validity(type),
            });

            return token;
        }

        public UserToken? FindValidUserToken(string token, TipoTokenUsuario type)
        {
            if (string.IsNullOrWhiteSpace(token))
                return null;

            var stored = _repository.FindUserTokenByHash(Hash(token));

            if (stored is null || stored.UtkType != type || stored.UtkUsedAt is not null || stored.UtkExpiresAt <= Now())
                return null;

            return stored;
        }

        public UserToken? ConsumeUserToken(string token, TipoTokenUsuario type)
        {
            var stored = FindValidUserToken(token, type);
            var now = Now();

            if (stored is null || !_repository.MarkUserTokenUsed(stored.UtkId, now))
                return null;

            stored.UtkUsedAt = now;

            return stored;
        }

        // Pelo banco, e não pelo rate limiter: vale para qualquer IP e depois de reiniciar o serviço.
        public bool ReachedHourlyEmailLimit(long userId)
            => _repository.CountUserTokensSince(userId, Now().AddHours(-1)) >= MaxEmailsPerHour;

        // Hora local, como o resto do banco: os containers rodam em America/Sao_Paulo.
        private DateTime Now() => _clock.GetLocalNow().DateTime;
    }
}
