using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Repositories
{
    public interface ICompanyRepository
    {
        List<Company> FindAllCompanies();

        Company? FindCompanyById(int companyId);

        bool CnpjInUse(string cnpj, int? exceptCompanyId = null);

        Company CreateNewCompany(Company company, User admin, Employee employee);

        Company UpdateCompany(Company company);
    }
}
