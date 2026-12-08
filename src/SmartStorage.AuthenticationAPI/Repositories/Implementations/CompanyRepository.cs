using SmartStorage_API.Model.Context;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Repositories.Implementations
{
    public class CompanyRepository(SmartStorageContext context) : ICompanyRepository
    {
        private readonly SmartStorageContext _context = context;

        public List<Company> FindAllCompanies()
        {
            return _context.Companies.OrderBy(c => c.ComName).ToList();
        }

        public Company? FindCompanyById(int companyId)
        {
            return _context.Companies.Find(companyId);
        }

        public bool CnpjInUse(string cnpj, int? exceptCompanyId = null)
        {
            return _context.Companies.Any(c => c.ComCnpj == cnpj && c.ComId != exceptCompanyId);
        }

        // Duas gravações, porque o id da empresa só existe depois da primeira: com o ComId zerado, o
        // SaveChanges poria o administrador e o colaborador na empresa de quem cadastra. A transação
        // é o que mantém o tudo ou nada.
        public Company CreateNewCompany(Company company, User admin, Employee employee)
        {
            using var transaction = _context.Database.BeginTransaction();

            _context.Companies.Add(company);
            _context.SaveChanges();

            admin.UseComId = company.ComId;
            employee.EmpComId = company.ComId;

            _context.Users.Add(admin);
            _context.Employees.Add(employee);
            _context.SaveChanges();

            transaction.Commit();

            return company;
        }

        public Company UpdateCompany(Company company)
        {
            _context.Companies.Update(company);
            _context.SaveChanges();

            return company;
        }
    }
}
