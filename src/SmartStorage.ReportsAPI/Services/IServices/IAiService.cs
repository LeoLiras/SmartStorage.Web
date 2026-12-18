namespace SmartStorage.ReportsAPI.Services.IServices
{
    public interface IAiService
    {
        Task<string> AskAI(string question);
    }
}
