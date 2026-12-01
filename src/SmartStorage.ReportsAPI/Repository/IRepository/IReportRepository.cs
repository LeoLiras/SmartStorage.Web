namespace SmartStorage.ReportsAPI.Repository.IRepository
{
    public interface IReportRepository
    {
        Task<byte[]> GenerateExcel(int year, int month);
        Task<byte[]> GeneratePdf(int year, int month);
    }
}
