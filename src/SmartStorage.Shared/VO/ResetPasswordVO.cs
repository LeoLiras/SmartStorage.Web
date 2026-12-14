namespace SmartStorage.Shared.VO
{
    // O token que veio no link do e-mail de redefinição e a senha nova (RF-39).
    public class ResetPasswordVO
    {
        public string Token { get; set; }

        public string NewPassword { get; set; }
    }
}
