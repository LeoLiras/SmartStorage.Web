using SmartStorage.Shared.VO;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Services
{
    public interface ICompanyService
    {
        List<Company> FindAllCompanies();
        Company FindCompanyById(int companyId);
        Company CreateNewCompany(CompanyCreateVO data);
        Company UpdateCompany(int companyId, CompanyUpdateVO data);
        Company SetCompanyActive(int companyId, CompanyActiveVO data);
        List<User> FindCompanyAdmins(int companyId);
        User CreateNewCompanyAdmin(int companyId, CompanyAdminVO data);
    }
}
