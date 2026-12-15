using SmartStorage_Shared.VO;

namespace SmartStorage.EmailAPI.Repository.Interfaces
{
    public interface IEmailRepository
    {
        Task NewProductEmail(NewProductAlertVO alert);

        Task LowStockEmail(LowStockAlertVO alert);

        Task EmailConfirmationEmail(EmailConfirmationVO confirmation);

        Task PasswordResetEmail(PasswordResetVO reset);

        Task PasswordChangedEmail(PasswordChangedVO changed);
    }
}
