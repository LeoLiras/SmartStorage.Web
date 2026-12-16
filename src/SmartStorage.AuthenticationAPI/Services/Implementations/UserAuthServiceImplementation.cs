using Microsoft.EntityFrameworkCore;
using SmartStorage.AuthenticationAPI.Contract;
using SmartStorage.AuthenticationAPI.Repositories;
using SmartStorage.Shared.Enum;
using SmartStorage.Shared.VO;
using SmartStorage.Shared.Validation;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Services.Implementations
{
    public class UserAuthServiceImplementation(IUserRepository repository, IPasswordHasher passwordHasher, IUserEmailService userEmail) : IUserAuthService

    {
        private readonly IUserRepository _repository = repository;

        private readonly IPasswordHasher _passwordHasher = passwordHasher;

        private readonly IUserEmailService _userEmail = userEmail;

        public User FindByUsername(string username)
        {
            return _repository.FindByUsername(username);
        }

        public string FindCompanyName(int companyId)
        {
            return _repository.FindCompanyName(companyId);
        }

        public bool IsCompanyActive(int companyId)
        {
            return _repository.IsCompanyActive(companyId);
        }

        public User FindUserById(int userId)
        {
            var user = _repository.FindById(userId);

            if (user is null)
                throw new BusinessException(UserNotFoundMessage);

            return user;
        }

        public List<User> FindAllUsers()
        {
            return _repository.FindAll();
        }

        private const string UserNotFoundMessage = "Usuário não encontrado com o ID informado";

        internal const string DuplicateUsernameMessage = "Já existe um usuário com esse nome.";

        internal const string DuplicateEmailMessage = "Já existe um usuário com esse e-mail.";

        private const string SamePasswordMessage = "A nova senha precisa ser diferente da atual.";

        // O administrador geral está acima das empresas: se o cadastro e a edição o aceitassem,
        // o administrador de uma empresa criaria um ou se promoveria.
        private static void EnsureCompanyUserType(TipoUsuario type)
        {
            if (type == TipoUsuario.AdministradorGeral)
                throw new BusinessException("Tipo de usuário inválido.");
        }

        // O administrador geral é da empresa padrão, mas o administrador dela não o gerencia:
        // trocando a senha dele, entraria como administrador geral.
        private User FindCompanyUser(long userId)
        {
            var user = _repository.FindById(userId);

            if (user is null || user.UseType == TipoUsuario.AdministradorGeral)
                throw new BusinessException(UserNotFoundMessage);

            return user;
        }

        // O administrador geral alcança os administradores de qualquer empresa e mais ninguém: o
        // usuário comum responde como inexistente até na empresa dele (RF-49, D-41).
        private User FindManagedUser(long userId, bool byGeneralAdmin)
        {
            if (!byGeneralAdmin)
                return FindCompanyUser(userId);

            return _repository.FindAdminById(userId)
                ?? throw new BusinessException(UserNotFoundMessage);
        }

        private static void EnsurePasswordPolicy(string password)
        {
            var reason = PasswordPolicy.Validate(password);

            if (reason is not null)
                throw new BusinessException(reason);
        }

        internal static void EnsureEmail(string email)
        {
            var reason = EmailPolicy.Validate(email);

            if (reason is not null)
                throw new BusinessException(reason);
        }

        // Estático e interno, como o EnsureEmail, porque o reset-password do link também troca a senha.
        internal static void EnsureNewPassword(IPasswordHasher passwordHasher, User user, string newPassword)
        {
            EnsurePasswordPolicy(newPassword);

            // Pelo hash, porque a senha atual só existe como hash no banco.
            if (passwordHasher.Verify(newPassword, user.Password))
                throw new BusinessException(SamePasswordMessage);
        }

        public User Create(AccountCredentialsVO dto)
        {
            if (dto == null) throw new ArgumentNullException(nameof(dto));

            EnsureCompanyUserType(dto.Type);

            EnsurePasswordPolicy(dto.Password);

            EnsureEmail(dto.Email);

            if (_repository.FindByUsername(dto.Username) is not null)
                throw new BusinessException(DuplicateUsernameMessage);

            var entity = new User
            {
                Username = dto.Username,
                FullName = dto.Fullname,
                UseType = dto.Type,
                Password = _passwordHasher.Hash(dto.Password),
                UseEmail = dto.Email.Trim(),
                UseEmailConfirmed = false,
                RefreshToken = string.Empty,
                RefreshTokenExpiryTime = null
            };

            User created;

            try
            {
                created = _repository.Create(entity);
            }
            // Dois cadastros do mesmo nome ao mesmo tempo passam os dois pela consulta acima;
            // quem barra o segundo é o índice único, e só essa violação vira recusa de regra.
            catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("UQ_users_user_name") == true)
            {
                throw new BusinessException(DuplicateUsernameMessage);
            }
            // O e-mail é único no sistema todo, e a consulta antes de gravar precisaria furar o filtro
            // de empresa; quem barra o repetido é só o índice.
            catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("UQ_User_email") == true)
            {
                throw new BusinessException(DuplicateEmailMessage);
            }

            _userEmail.SendEmailConfirmation(created);

            return created;
        }

        public User UpdateUser(long userId, UserUpdateVO data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            EnsureCompanyUserType(data.Type);

            var user = FindCompanyUser(userId);

            var sendLink = ChangeEmail(user, data.Email);

            user.FullName = data.FullName;
            user.UseType = data.Type;

            return SaveUser(user, sendLink);
        }

        // Devolve se um link de confirmação novo precisa sair. Vazio mantém o e-mail.
        private static bool ChangeEmail(User user, string email)
        {
            if (string.IsNullOrWhiteSpace(email))
                return false;

            EnsureEmail(email);

            var address = email.Trim();

            // Voltar ao endereço atual cancela a troca que esperava confirmação.
            if (string.Equals(address, user.UseEmail, StringComparison.OrdinalIgnoreCase))
            {
                user.UsePendingEmail = null;
                return false;
            }

            if (string.Equals(address, user.UsePendingEmail, StringComparison.OrdinalIgnoreCase))
                return false;

            // Com o e-mail atual ainda sem confirmação, não há endereço provado a preservar: o novo
            // o substitui, e o login continua barrado até a confirmação (RN-37). Nos outros casos, o
            // novo espera a confirmação e o atual, ou a falta dele, continua valendo (RF-38).
            if (!string.IsNullOrEmpty(user.UseEmail) && !user.UseEmailConfirmed)
                user.UseEmail = address;
            else
                user.UsePendingEmail = address;

            return true;
        }

        private User SaveUser(User user, bool sendLink)
        {
            User saved;

            // A consulta antes de gravar precisaria furar o filtro de empresa; quem barra o e-mail
            // repetido, confirmado ou à espera de confirmação, são os índices.
            try
            {
                saved = _repository.Update(user);
            }
            catch (DbUpdateException ex) when (
                ex.InnerException?.Message.Contains("UQ_User_email") == true ||
                ex.InnerException?.Message.Contains("UQ_User_pending_email") == true)
            {
                throw new BusinessException(DuplicateEmailMessage);
            }

            if (sendLink)
                _userEmail.SendEmailConfirmation(user);

            return saved;
        }

        public User SetPassword(long userId, string requesterUsername, bool byGeneralAdmin, UserPasswordVO data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            if (string.IsNullOrWhiteSpace(data.NewPassword))
                throw new BusinessException("A nova senha é obrigatória.");

            var user = FindManagedUser(userId, byGeneralAdmin);

            // A própria senha só muda com a atual, pelo my-account (RF-03a).
            if (user.Username == requesterUsername)
                throw new BusinessException("Para alterar a própria senha, use a sua conta.");

            EnsureNewPassword(_passwordHasher, user, data.NewPassword);

            user.Password = _passwordHasher.Hash(data.NewPassword);

            // Quem tinha a senha antiga não continua logado com ela (RF-46).
            EndSessions(user);

            return _repository.Update(user);
        }

        public User SetActive(long userId, string requesterUsername, bool byGeneralAdmin, UserActiveVO data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            if (data.Active is not bool active)
                throw new BusinessException("Informe se o usuário fica ativo.");

            var user = FindManagedUser(userId, byGeneralAdmin);

            if (!active && user.Username == requesterUsername)
                throw new BusinessException("Você não pode desativar a própria conta.");

            user.UseActive = active;

            // Reativar não precisa: o usuário inativo já não tem sessão para encerrar.
            if (!active)
                EndSessions(user);

            return _repository.Update(user);
        }

        // O carimbo novo derruba o access token na próxima requisição; sem o refresh token,
        // a sessão também não renova.
        internal static void EndSessions(User user)
        {
            user.UseSessionStamp = Guid.NewGuid();
            user.RefreshToken = null;
        }

        public User UpdateMyAccount(string username, MyAccountUpdateVO data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            var user = _repository.FindByUsername(username);

            if (user is null)
                throw new BusinessException("Usuário não existe.");

            if (!_passwordHasher.Verify(data.CurrentPassword, user.Password))
                throw new BusinessException("A senha atual está incorreta.");

            if (!string.IsNullOrWhiteSpace(data.NewPassword))
            {
                EnsureNewPassword(_passwordHasher, user, data.NewPassword);

                user.Password = _passwordHasher.Hash(data.NewPassword);
            }

            var sendLink = ChangeEmail(user, data.Email);

            user.FullName = data.FullName;

            return SaveUser(user, sendLink);
        }

        public User Update(User user)
        {
            return _repository.Update(user);
        }

        public bool RevokeToken(string username)
        {
            var user = _repository.FindByUsername(username);
            if (user == null) return false;
            user.RefreshToken = null;
            _repository.Update(user);
            return true;
        }

        public void DeleteUser(int userId)
        {
            // Pelo tipo, e não pelo FindCompanyUser: excluir um id inexistente não é recusado.
            if (_repository.FindById(userId)?.UseType == TipoUsuario.AdministradorGeral)
                throw new BusinessException(UserNotFoundMessage);

            if (_repository.HasStockMovements(userId))
                throw new BusinessException("Não é possível excluir o usuário pois há movimentações de estoque registradas por ele.");

            _repository.Delete(userId);
        }
    }
}
