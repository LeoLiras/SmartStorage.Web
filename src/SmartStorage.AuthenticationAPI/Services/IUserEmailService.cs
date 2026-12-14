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

        /// <summary>
        /// Manda o link de redefinição só a quem tem e-mail confirmado. Não devolve nada nem lança:
        /// a resposta é a mesma exista o usuário ou não (RN-35).
        /// </summary>
        void ForgotPassword(ForgotPasswordVO data);

        /// <summary>
        /// Troca a senha pelo link, encerra as sessões abertas e avisa por e-mail (RF-39, RF-46).
        /// </summary>
        void ResetPassword(ResetPasswordVO data);
    }
}
