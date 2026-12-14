using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SmartStorage.AuthenticationAPI.Contract;
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.Enum;
using SmartStorage.Shared.Validation;
using SmartStorage.Shared.VO;
using SmartStorage_Shared.Model;
using System.Security.Claims;

namespace SmartStorage.AuthenticationAPI.Services.Implementations
{
    public class LoginServiceImplementation : ILoginService
    {
        private const string DATE_FORMAT = "yyyy-MM-dd HH:mm:ss";

        private readonly IUserAuthService _userAuthService;
        private readonly IPasswordHasher _passwordHasher;
        private readonly ITokenGenerator _tokenService;
        private readonly TokenConfiguration _configurations;

        public LoginServiceImplementation(
            IUserAuthService userAuthService,
            IPasswordHasher passwordHasher,
            ITokenGenerator tokenService,
            TokenConfiguration configurations)
        {
            _userAuthService = userAuthService;
            _passwordHasher = passwordHasher;
            _tokenService = tokenService;
            _configurations = configurations;
        }

        public TokenVO ValidateCredentials(UserVO userDto)
        {
            var user = _userAuthService.FindByUsername(userDto.Username);

            if (user == null) return null;

            // O inativo recebe a mesma resposta da senha errada, para o login não revelar quais
            // usuários existem (D-31); a senha é conferida antes, como em qualquer tentativa.
            if (!_passwordHasher.Verify(userDto.Password, user.Password) || !user.UseActive)
                return null;

            // Só aqui, com a senha já conferida: quem lê o aviso provou ter a senha, então ele não
            // revela usuários (D-51).
            if (!_userAuthService.IsCompanyActive(user.UseComId))
                throw new BusinessException("Empresa inativa.");

            // Depois da empresa, porque confirmar o e-mail não adiantaria com ela fechada. Quem não
            // tem e-mail, cadastrado antes da #29, continua entrando (RN-37).
            if (!string.IsNullOrEmpty(user.UseEmail) && !user.UseEmailConfirmed)
                throw new BusinessException("E-mail não confirmado.");

            return GenerateToken(user, DateTime.Now.AddHours(_configurations.SessionHours));
        }

        public TokenVO ValidateCredentials(TokenVO token)
        {
            ClaimsPrincipal principal;

            // Assinatura errada e texto que nem é JWT lançam do validador; são o cliente
            // apresentando credencial ruim, então respondem 401 como o refresh token errado.
            try
            {
                principal = _tokenService.GetPrincipalFromExpiredToken(token.AccessToken);
            }
            catch (Exception ex) when (ex is SecurityTokenException or ArgumentException)
            {
                return null;
            }

            var username = principal.Identity?.Name;

            if (string.IsNullOrWhiteSpace(username)) return null;

            var user = _userAuthService.FindByUsername(username);

            // O revoke zera o RefreshToken: sem a checagem de vazio, um refresh token nulo no corpo
            // conferia com o do banco e renovava a sessão de quem já tinha saído.
            if (user == null ||
                !user.UseActive ||
                string.IsNullOrEmpty(token.RefreshToken) ||
                user.RefreshToken != token.RefreshToken ||
                user.RefreshTokenExpiryTime is not DateTime sessionEnd ||
                sessionEnd <= DateTime.Now ||
                !_userAuthService.IsCompanyActive(user.UseComId)
                )
                return null;

            // As claims saem do usuário no banco, e não do token antigo, para a troca de papel valer já neste refresh.
            // O fim da sessão é o do login: o refresh troca o refresh token sem estender o prazo (D-23).
            return GenerateToken(user, sessionEnd);
        }

        public AccountCredentialsVO Create(AccountCredentialsVO dto)
        {
            var user = _userAuthService.Create(dto);

            return new AccountCredentialsVO
            {
                Username = user.Username,
                Fullname = user.FullName,
                Password = "************"
            };
        }

        public bool RevokeToken(string username)
        {
            return _userAuthService.RevokeToken(username);
        }

        // Tipo sem papel definido falha em vez de cair num padrão: com um padrão, um tipo novo
        // ganharia em silêncio o acesso de outro.
        private static string RoleOf(TipoUsuario type) => type switch
        {
            TipoUsuario.Usuario => Role.Client,
            TipoUsuario.Administrador => Role.Admin,
            TipoUsuario.AdministradorGeral => Role.GeneralAdmin,
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Tipo de usuário sem papel.")
        };

        private TokenVO GenerateToken(User user, DateTime sessionEnd)
        {
            var createdDate = DateTime.Now;

            // O que vier primeiro: com 60 minutos fixos, um refresh perto do fim levaria a sessão a até 10 horas.
            var expirationDate = createdDate.AddMinutes(_configurations.Minutes);
            if (sessionEnd < expirationDate)
                expirationDate = sessionEnd;

            List<Claim> claims =
                [
                    new Claim(JwtRegisteredClaimNames.Jti,
                        Guid.NewGuid().ToString("N")),

                    new Claim(JwtRegisteredClaimNames.UniqueName,
                        user.Username),

                    new Claim(ClaimTypes.Role,
                        RoleOf(user.UseType)),

                    new Claim(SessionClaims.SessionStamp,
                        user.UseSessionStamp.ToString()),

                    new Claim(CompanyClaims.CompanyId,
                        user.UseComId.ToString()),

                    new Claim(CompanyClaims.CompanyName,
                        _userAuthService.FindCompanyName(user.UseComId))
                ];

            var accessToken = _tokenService.GenerateAccessToken(claims, expirationDate);

            var refreshToken = _tokenService.GenerateRefreshToken();

            user.RefreshToken = refreshToken;
            user.RefreshTokenExpiryTime = sessionEnd;

            _userAuthService.Update(user);

            return new TokenVO
            {
                Authenticated = true,
                Created = createdDate.ToString(DATE_FORMAT),
                Expiration = expirationDate.ToString(DATE_FORMAT),
                AccessToken = accessToken,
                RefreshToken = refreshToken
            };
        }

    }
}
