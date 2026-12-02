using SmartStorage_Shared.VO;

namespace SmartStorage.ReportsAPI.Repository.IRepository
{
    public interface IDashboardRepository
    {
        Task<DashboardVO> GetDashboard(int year, int month, DateTime today);
    }
}
