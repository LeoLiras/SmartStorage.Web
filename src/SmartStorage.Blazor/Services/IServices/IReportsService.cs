using SmartStorage_Shared.VO;

namespace SmartStorage.Blazor.Services.IServices
{
    public interface IReportsService
    {
        Task<byte[]> GenerateExcel(int year, int month);
        Task<byte[]> GeneratePdf(int year, int month);
        Task<DashboardVO> GetDashboard(int year, int month);
    }
}
