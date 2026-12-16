using SmartStorage.Shared.VO;

namespace SmartStorage.Blazor.Services.IServices
{
    public interface ICompanyService
    {
        Task<List<CompanyVO>> GetCompanies();

        Task<CompanyVO> GetCompanyById(int companyId);

        Task<CompanyVO> CreateCompany(CompanyCreateVO company);

        Task<CompanyVO> UpdateCompany(int companyId, CompanyUpdateVO company);

        Task<CompanyVO> SetCompanyActive(int companyId, bool active);

        Task<List<UserAccountVO>> GetCompanyAdmins(int companyId);

        Task<UserAccountVO> CreateCompanyAdmin(int companyId, CompanyAdminVO admin);
    }
}
