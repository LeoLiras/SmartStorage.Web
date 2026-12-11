namespace SmartStorage.AuthenticationAPI.Contract
{
    public interface IFrontendLinks
    {
        string ConfirmEmail(string token);

        string ResetPassword(string token);
    }
}
