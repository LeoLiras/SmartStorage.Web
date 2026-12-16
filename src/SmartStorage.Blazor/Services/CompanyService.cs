using SmartStorage.Blazor.Services.IServices;
using SmartStorage.Blazor.Utils.API;
using SmartStorage.Shared.VO;
using System.Net.Http.Json;

namespace SmartStorage.Blazor.Services
{
    public class CompanyService : ICompanyService
    {
        #region Properties

        private readonly HttpClient _client;

        public const string BasePath = "api/companies/v1";

        #endregion

        #region Constructors

        public CompanyService(HttpClient client)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
        }

        #endregion

        #region Methods

        public async Task<List<CompanyVO>> GetCompanies()
        {
            var response = await _client.GetAsync(BasePath);

            return await response.ReadApiAsync<List<CompanyVO>>();
        }

        public async Task<CompanyVO> GetCompanyById(int companyId)
        {
            var response = await _client.GetAsync($"{BasePath}/{companyId}");

            return await response.ReadApiAsync<CompanyVO>();
        }

        public async Task<CompanyVO> CreateCompany(CompanyCreateVO company)
        {
            ArgumentNullException.ThrowIfNull(company);

            var response = await _client.PostAsJsonAsync(BasePath, company);

            return await response.ReadApiAsync<CompanyVO>();
        }

        public async Task<CompanyVO> UpdateCompany(int companyId, CompanyUpdateVO company)
        {
            ArgumentNullException.ThrowIfNull(company);

            var response = await _client.PutAsJsonAsync($"{BasePath}/{companyId}", company);

            return await response.ReadApiAsync<CompanyVO>();
        }

        public async Task<CompanyVO> SetCompanyActive(int companyId, bool active)
        {
            var response = await _client.PatchAsJsonAsync($"{BasePath}/{companyId}/active", new CompanyActiveVO { Active = active });

            return await response.ReadApiAsync<CompanyVO>();
        }

        public async Task<List<UserAccountVO>> GetCompanyAdmins(int companyId)
        {
            var response = await _client.GetAsync($"{BasePath}/{companyId}/admins");

            return await response.ReadApiAsync<List<UserAccountVO>>();
        }

        public async Task<UserAccountVO> CreateCompanyAdmin(int companyId, CompanyAdminVO admin)
        {
            ArgumentNullException.ThrowIfNull(admin);

            var response = await _client.PostAsJsonAsync($"{BasePath}/{companyId}/admins", admin);

            return await response.ReadApiAsync<UserAccountVO>();
        }

        #endregion
    }
}
