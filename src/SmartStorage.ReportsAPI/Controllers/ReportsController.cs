using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartStorage.ReportsAPI.Repository.IRepository;
using SmartStorage.Shared.Auth;

namespace SmartStorage.ReportsAPI.Controllers
{
    [Route("api/storage/[controller]/v{version:apiVersion}")]
    [ApiVersion($"{Utils.Utils.apiVersion}")]
    [ApiController]
    public class ReportsController : ControllerBase
    {
        #region Properties

        private readonly IReportRepository _reportRepository;

        #endregion

        #region Constructors

        public ReportsController(IReportRepository reportRepository)
        {
            _reportRepository = reportRepository;
        }

        #endregion

        #region Methods
        [Authorize]
        [HttpGet("export-excel")]
        public async Task<ActionResult> GenerateExcel()
        {
            var today = DateTime.Today;

            var report = await _reportRepository.GenerateExcel(today.Year, today.Month);

            return File(
                report,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"Vendas {today.Month}-{today.Year}.xlsx"
            );
        }

        [Authorize]
        [HttpGet("export-pdf")]
        public async Task<ActionResult> GeneratePdf()
        {
            var today = DateTime.Today;

            return File(
                await _reportRepository.GeneratePdf(today.Year, today.Month),
                "application/pdf",
                $"Vendas {today.Month}-{today.Year}.pdf"
            );
        }

        #endregion
    }
}
