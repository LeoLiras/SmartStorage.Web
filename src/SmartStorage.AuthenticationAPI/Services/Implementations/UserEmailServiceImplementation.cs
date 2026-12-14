using Microsoft.EntityFrameworkCore;
using SmartStorage.AuthenticationAPI.Contract;
using SmartStorage.AuthenticationAPI.Repositories;
using SmartStorage.MessageBus;
using SmartStorage.Shared.Enum;
using SmartStorage.Shared.Validation;
using SmartStorage.Shared.VO;
using SmartStorage_Shared.Model;
using SmartStorage_Shared.VO;

namespace SmartStorage.AuthenticationAPI.Services.Implementations
{
    public class UserEmailServiceImplementation : IUserEmailService
    {
        #region Propriedades

        internal const string InvalidLinkMessage = "Link inválido ou vencido.";

        private readonly IUserRepository _users;

        private readonly IUserTokenService _tokens;

        private readonly IFrontendLinks _links;

        private readonly IRabbitMQMessageSender _sender;

        private readonly IPasswordHasher _passwordHasher;

        private readonly TimeProvider _clock;

        private readonly ILogger<UserEmailServiceImplementation> _logger;

        #endregion

        #region Construtores

        public UserEmailServiceImplementation(
            IUserRepository users,
            IUserTokenService tokens,
            IFrontendLinks links,
            IRabbitMQMessageSender sender,
            IPasswordHasher passwordHasher,
            TimeProvider clock,
            ILogger<UserEmailServiceImplementation> logger)
        {
            _users = users;
            _tokens = tokens;
            _links = links;
            _sender = sender;
            _passwordHasher = passwordHasher;
            _clock = clock;
            _logger = logger;
        }

        #endregion

        #region Métodos

        public void SendEmailConfirmation(User user)
        {
            var token = _tokens.IssueUserToken(user.Id, TipoTokenUsuario.ConfirmacaoEmail);

            Publish(new EmailConfirmationVO
            {
                FullName = user.FullName,
                // Numa troca, o link vai para o endereço novo; o atual continua valendo até lá.
                Email = string.IsNullOrEmpty(user.UsePendingEmail) ? user.UseEmail : user.UsePendingEmail,
                Link = _links.ConfirmEmail(token)
            }, EmailConfirmationVO.QueueName, "de confirmação", user.Id);
        }

        public void ConfirmEmail(ConfirmEmailVO data)
        {
            var token = _tokens.ConsumeUserToken(data?.Token, TipoTokenUsuario.ConfirmacaoEmail);

            // Token inexistente, vencido, usado ou de outro tipo recebem a mesma recusa, para a
            // resposta não contar qual foi (RN-35).
            if (token is null)
                throw new BusinessException(InvalidLinkMessage);

            var user = _users.FindUserTokenOwner(token.UtkUseId)
                ?? throw new BusinessException(InvalidLinkMessage);

            // Só o link mais recente vale, então o da troca é o do endereço pendente.
            if (!string.IsNullOrEmpty(user.UsePendingEmail))
            {
                user.UseEmail = user.UsePendingEmail;
                user.UsePendingEmail = null;
            }

            user.UseEmailConfirmed = true;
            user.UseEmailConfirmedAt = _clock.GetLocalNow().DateTime;

            // O endereço novo pode ter sido confirmado por outro usuário enquanto esperava.
            try
            {
                _users.Update(user);
            }
            catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("UQ_User_email") == true)
            {
                throw new BusinessException(UserAuthServiceImplementation.DuplicateEmailMessage);
            }
        }

        public void ResendEmailConfirmation(ResendConfirmationVO data)
        {
            if (string.IsNullOrWhiteSpace(data?.Username))
                return;

            var user = _users.FindByUsername(data.Username);

            // Há link a reenviar com uma troca à espera ou com o e-mail do cadastro sem confirmação.
            var awaitingConfirmation = !string.IsNullOrEmpty(user?.UsePendingEmail) ||
                (!string.IsNullOrEmpty(user?.UseEmail) && !user.UseEmailConfirmed);

            if (user is null ||
                !user.UseActive ||
                !awaitingConfirmation ||
                !_users.IsCompanyActive(user.UseComId) ||
                ReachedHourlyEmailLimit(user))
                return;

            SendEmailConfirmation(user);
        }

        public void ForgotPassword(ForgotPasswordVO data)
        {
            var login = data?.Login?.Trim();

            if (string.IsNullOrEmpty(login))
                return;

            // Pelo username primeiro, porque é o que o login usa; o e-mail é para quem o esqueceu.
            var user = _users.FindByUsername(login) ?? _users.FindByEmail(login);

            // Sem e-mail confirmado, o link iria para um endereço que ninguém provou ter; essa
            // pessoa continua dependendo do administrador. Os cinco casos respondem igual (RN-35).
            if (user is null ||
                !user.UseActive ||
                string.IsNullOrEmpty(user.UseEmail) ||
                !user.UseEmailConfirmed ||
                !_users.IsCompanyActive(user.UseComId) ||
                ReachedHourlyEmailLimit(user))
                return;

            // O IssueUserToken invalida o link de redefinição pedido antes.
            var token = _tokens.IssueUserToken(user.Id, TipoTokenUsuario.RedefinicaoSenha);

            Publish(new PasswordResetVO
            {
                FullName = user.FullName,
                Email = user.UseEmail,
                Link = _links.ResetPassword(token)
            }, PasswordResetVO.QueueName, "de redefinição de senha", user.Id);
        }

        public void ResetPassword(ResetPasswordVO data)
        {
            // Conferido antes de usar: a senha recusada não gasta o link, e a pessoa tenta outra.
            var token = _tokens.FindValidUserToken(data?.Token, TipoTokenUsuario.RedefinicaoSenha)
                ?? throw new BusinessException(InvalidLinkMessage);

            var user = _users.FindUserTokenOwner(token.UtkUseId);

            // Desativado ou de empresa desativada depois do pedido: o link deixa de valer.
            if (user is null || !user.UseActive || !_users.IsCompanyActive(user.UseComId))
                throw new BusinessException(InvalidLinkMessage);

            UserAuthServiceImplementation.EnsureNewPassword(_passwordHasher, user, data.NewPassword);

            // De dois envios do mesmo link ao mesmo tempo, só um usa o token.
            if (_tokens.ConsumeUserToken(data.Token, TipoTokenUsuario.RedefinicaoSenha) is null)
                throw new BusinessException(InvalidLinkMessage);

            user.Password = _passwordHasher.Hash(data.NewPassword);

            // Quem tinha a senha antiga não continua logado com ela (RF-46).
            UserAuthServiceImplementation.EndSessions(user);

            _users.Update(user);

            // Para quem não pediu a troca saber que ela aconteceu.
            Publish(new PasswordChangedVO
            {
                FullName = user.FullName,
                Email = user.UseEmail,
                ChangedAt = _clock.GetLocalNow().DateTime
            }, PasswordChangedVO.QueueName, "de senha alterada", user.Id);
        }

        // O e-mail a mais não sai, mas a resposta continua a mesma, para o limite não contar quem
        // existe (RN-35).
        private bool ReachedHourlyEmailLimit(User user)
        {
            if (!_tokens.ReachedHourlyEmailLimit(user.Id))
                return false;

            _logger.LogWarning("Limite de e-mails por hora atingido pelo usuário {UserId}.", user.Id);
            return true;
        }

        // Falha ao publicar só vai para o log: o que o e-mail avisa já foi gravado.
        private void Publish(BaseMessage message, string queueName, string kind, long userId)
        {
            try
            {
                _sender.SendMessage(message, queueName);
            }
            catch (Exception ex)
            {
                // Sem o link nem o endereço no log: o link carrega o token.
                _logger.LogError(ex, "Falha ao publicar o e-mail {Kind} do usuário {UserId}.", kind, userId);
            }
        }

        #endregion
    }
}
