namespace SmartStorage.Shared.VO
{
    // Pelo username, e não pelo e-mail, porque é o que a tela de login já tem quando recusa o
    // e-mail pendente (RF-38).
    public class ResendConfirmationVO
    {
        public string Username { get; set; }
    }
}
