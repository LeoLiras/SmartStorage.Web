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

        private readonly TimeProvider _clock;

        private readonly ILogger<UserEmailServiceImplementation> _logger;

        #endregion

        #region Construtores

        public UserEmailServiceImplementation(
            IUserRepository users,
            IUserTokenService tokens,
            IFrontendLinks links,
            IRabbitMQMessageSender sender,
            TimeProvider clock,
            ILogger<UserEmailServiceImplementation> logger)
        {
            _users = users;
            _tokens = tokens;
            _links = links;
            _sender = sender;
            _clock = clock;
            _logger = logger;
        }

        #endregion

        #region Métodos

        public void SendEmailConfirmation(User user)
        {
            var token = _tokens.IssueUserToken(user.Id, TipoTokenUsuario.ConfirmacaoEmail);

            var message = new EmailConfirmationVO
            {
                FullName = user.FullName,
                Email = user.UseEmail,
                Link = _links.ConfirmEmail(token)
            };

            try
            {
                _sender.SendMessage(message, EmailConfirmationVO.QueueName);
            }
            catch (Exception ex)
            {
                // Sem o link nem o endereço no log: o link carrega o token.
                _logger.LogError(ex, "Falha ao publicar o e-mail de confirmação do usuário {UserId}.", user.Id);
            }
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

            user.UseEmailConfirmed = true;
            user.UseEmailConfirmedAt = _clock.GetLocalNow().DateTime;

            _users.Update(user);
        }

        public void ResendEmailConfirmation(ResendConfirmationVO data)
        {
            if (string.IsNullOrWhiteSpace(data?.Username))
                return;

            var user = _users.FindByUsername(data.Username);

            if (user is null ||
                !user.UseActive ||
                string.IsNullOrEmpty(user.UseEmail) ||
                user.UseEmailConfirmed ||
                !_users.IsCompanyActive(user.UseComId))
                return;

            SendEmailConfirmation(user);
        }

        #endregion
    }
}
