using SmartStorage.Blazor.Services.IServices;
using SmartStorage.Blazor.Utils.API;
using SmartStorage_Shared.VO;

namespace SmartStorage.Blazor.Services
{
    public class ReportsService : IReportsService
    {
        #region Properties

        private readonly HttpClient _client;
        public const string BasePath = $"api/storage/reports/v1";

        #endregion

        #region Constructors

        public ReportsService(HttpClient client)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
        }

        #endregion

        #region Methods

        public async Task<byte[]> GenerateExcel(int year, int month)
        {
            Console.WriteLine(_client.BaseAddress);
            var response = await _client.GetAsync($"{BasePath}/export-excel?month={month}&year={year}");

            if (!response.IsSuccessStatusCode)
                throw new ApiException((int)response.StatusCode, await response.Content.ReadAsStringAsync());

            return await response.Content.ReadAsByteArrayAsync();
        }

        public async Task<byte[]> GeneratePdf(int year, int month)
        {
            var response = await _client.GetAsync($"{BasePath}/export-pdf?month={month}&year={year}");

            if (!response.IsSuccessStatusCode)
                throw new ApiException((int)response.StatusCode, await response.Content.ReadAsStringAsync());

            return await response.Content.ReadAsByteArrayAsync();
        }

        public async Task<DashboardVO> GetDashboard(int year, int month)
        {
            var response = await _client.GetAsync($"{BasePath}/dashboard?month={month}&year={year}");

            return await response.ReadApiAsync<DashboardVO>();
        }

        #endregion
    }
}
