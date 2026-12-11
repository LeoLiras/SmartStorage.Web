namespace SmartStorage.EmailAPI.Config
{
    public class EmailSettings
    {
        public string Provedor { get; set; }
        public int Porta { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }
        public string Destinatario { get; set; }
    }
}
