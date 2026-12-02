using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartStorage.ReportsAPI.Repository;
using SmartStorage.ReportsAPI.Repository.IRepository;
using SmartStorage.Shared.Auth;
using SmartStorage_Shared.VO;

namespace SmartStorage.ReportsAPI.Controllers
{
    [Route("api/storage/[controller]/v{version:apiVersion}")]
    [ApiVersion($"{Utils.Utils.apiVersion}")]
    [ApiController]
    public class ReportsController : ControllerBase
    {
        #region Properties

        private readonly IReportRepository _reportRepository;

        private readonly IDashboardRepository _dashboardRepository;

        #endregion

        #region Constructors

        public ReportsController(IReportRepository reportRepository, IDashboardRepository dashboardRepository)
        {
            _reportRepository = reportRepository;
            _dashboardRepository = dashboardRepository;
        }

        #endregion

        #region Methods
        [Authorize]
        [HttpGet("export-excel")]
        public async Task<ActionResult> GenerateExcel([FromQuery] int? month, [FromQuery] int? year)
        {
            var (selectedYear, selectedMonth) = ReportPeriod.Resolve(month, year, DateTime.Today);

            var report = await _reportRepository.GenerateExcel(selectedYear, selectedMonth);

            return File(
                report,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"Vendas {selectedMonth}-{selectedYear}.xlsx"
            );
        }

        [Authorize]
        [HttpGet("export-pdf")]
        public async Task<ActionResult> GeneratePdf([FromQuery] int? month, [FromQuery] int? year)
        {
            var (selectedYear, selectedMonth) = ReportPeriod.Resolve(month, year, DateTime.Today);

            return File(
                await _reportRepository.GeneratePdf(selectedYear, selectedMonth),
                "application/pdf",
                $"Vendas {selectedMonth}-{selectedYear}.pdf"
            );
        }

        [Authorize]
        [HttpGet("dashboard")]
        public async Task<ActionResult<DashboardVO>> GetDashboard([FromQuery] int? year, [FromQuery] int? month)
        {
            var (selectedYear, selectedMonth) = ReportPeriod.Resolve(month, year, DateTime.Today);

            return Ok(await _dashboardRepository.GetDashboard(selectedYear, selectedMonth, DateTime.Today));
        }

        #endregion
    }
}
