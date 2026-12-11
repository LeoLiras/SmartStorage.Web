using SmartStorage.Shared.VO;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Services
{
    public interface IUserEmailService
    {
        /// <summary>
        /// Gera o link de confirmação e o põe na fila da EmailAPI. Falha ao publicar só vai para o
        /// log: o usuário já foi gravado e pode pedir o reenvio.
        /// </summary>
        void SendEmailConfirmation(User user);

        void ConfirmEmail(ConfirmEmailVO data);

        /// <summary>
        /// Não devolve nada nem lança: a resposta é a mesma exista o usuário ou não (RN-35).
        /// </summary>
        void ResendEmailConfirmation(ResendConfirmationVO data);
    }
}
