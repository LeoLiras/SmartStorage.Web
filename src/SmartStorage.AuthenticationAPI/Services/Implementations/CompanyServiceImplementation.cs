using Microsoft.EntityFrameworkCore;
using SmartStorage.AuthenticationAPI.Contract;
using SmartStorage.AuthenticationAPI.Repositories;
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.Enum;
using SmartStorage.Shared.Validation;
using SmartStorage.Shared.VO;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Services.Implementations
{
    public class CompanyServiceImplementation : ICompanyService
    {
        #region Propriedades

        private const string DuplicateCnpjMessage = "Já existe uma empresa com esse CNPJ.";

        private readonly ICompanyRepository _companies;

        private readonly IUserRepository _users;

        private readonly IPasswordHasher _passwordHasher;

        private readonly ICompanyContext _companyContext;

        private readonly IUserEmailService _userEmail;

        #endregion

        #region Construtores

        public CompanyServiceImplementation(
            ICompanyRepository companies,
            IUserRepository users,
            IPasswordHasher passwordHasher,
            ICompanyContext companyContext,
            IUserEmailService userEmail)
        {
            _companies = companies;
            _users = users;
            _passwordHasher = passwordHasher;
            _companyContext = companyContext;
            _userEmail = userEmail;
        }

        #endregion

        #region Métodos

        public List<Company> FindAllCompanies()
        {
            return _companies.FindAllCompanies();
        }

        public Company FindCompanyById(int companyId)
        {
            return _companies.FindCompanyById(companyId)
                ?? throw new BusinessException("Empresa não encontrada com o ID informado");
        }

        public Company CreateNewCompany(CompanyCreateVO data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            EnsureCompanyData(data);
            EnsureAdmin(data.Admin);

            if (_companies.CnpjInUse(data.Cnpj))
                throw new BusinessException(DuplicateCnpjMessage);

            EnsureUsernameAvailable(data.Admin.Username);

            var now = DateTime.Now;

            var company = new Company
            {
                ComName = data.Name.Trim(),
                ComCnpj = data.Cnpj,
                ComDateRegister = now
            };

            var admin = BuildAdmin(data.Admin);

            // Sem ele, a importação de NF-e da empresa recusaria o produto novo sem colaborador.
            var employee = new Employee
            {
                EmpName = Employee.DefaultEmployeeName,
                EmpCpf = Employee.DefaultEmployeeCpf,
                EmpRg = Employee.DefaultEmployeeRg,
                EmpDateRegister = now
            };

            var created = Save(() => _companies.CreateNewCompany(company, admin, employee));

            // Depois do commit, para não mandar link de um administrador que a transação desfez.
            _userEmail.SendEmailConfirmation(admin);

            return created;
        }

        public Company UpdateCompany(int companyId, CompanyUpdateVO data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            var company = FindCompanyById(companyId);

            EnsureCompanyData(data);

            if (_companies.CnpjInUse(data.Cnpj, companyId))
                throw new BusinessException(DuplicateCnpjMessage);

            company.ComName = data.Name.Trim();
            company.ComCnpj = data.Cnpj;

            return Save(() => _companies.UpdateCompany(company));
        }

        public Company SetCompanyActive(int companyId, CompanyActiveVO data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            if (data.Active is not bool active)
                throw new BusinessException("Informe se a empresa fica ativa.");

            var company = FindCompanyById(companyId);

            // Só o administrador geral chega aqui, então a empresa do token é a dele: desativá-la o
            // trancaria para fora, sem ninguém que pudesse reativá-la (RN-33).
            if (!active && companyId == _companyContext.CompanyId)
                throw new BusinessException("A empresa do administrador geral não pode ser desativada.");

            company.ComActive = active;

            return _companies.UpdateCompany(company);
        }

        public List<User> FindCompanyAdmins(int companyId)
        {
            var company = FindCompanyById(companyId);

            return _users.FindCompanyAdmins(company.ComId);
        }

        public User CreateNewCompanyAdmin(int companyId, CompanyAdminVO data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            var company = FindCompanyById(companyId);

            EnsureAdmin(data);
            EnsureUsernameAvailable(data.Username);

            var admin = BuildAdmin(data);

            // Explícita: sem ela, o SaveChanges poria o administrador na empresa do administrador geral.
            admin.UseComId = company.ComId;

            var created = Save(() => _users.Create(admin));

            _userEmail.SendEmailConfirmation(created);

            return created;
        }

        private User BuildAdmin(CompanyAdminVO admin)
            => new()
            {
                Username = admin.Username,
                FullName = admin.FullName,
                UseType = TipoUsuario.Administrador,
                Password = _passwordHasher.Hash(admin.Password),
                UseEmail = admin.Email.Trim(),
                UseEmailConfirmed = false,
                RefreshToken = string.Empty,
                RefreshTokenExpiryTime = null
            };

        private void EnsureUsernameAvailable(string username)
        {
            if (_users.FindByUsername(username) is not null)
                throw new BusinessException(UserAuthServiceImplementation.DuplicateUsernameMessage);
        }

        private static void EnsureCompanyData(CompanyUpdateVO data)
        {
            if (string.IsNullOrWhiteSpace(data.Name))
                throw new BusinessException("O nome da empresa é obrigatório.");

            EnsureLength(data.Name.Trim(), 120);

            if (!CnpjPolicy.IsValid(data.Cnpj))
                throw new BusinessException("CNPJ inválido.");
        }

        private static void EnsureAdmin(CompanyAdminVO admin)
        {
            if (string.IsNullOrWhiteSpace(admin?.Username))
                throw new BusinessException("Informe o usuário do administrador.");

            EnsureLength(admin.Username, 50);

            if (string.IsNullOrWhiteSpace(admin.FullName))
                throw new BusinessException("Informe o nome completo do administrador.");

            EnsureLength(admin.FullName, 120);

            var reason = PasswordPolicy.Validate(admin.Password);

            if (reason is not null)
                throw new BusinessException(reason);

            UserAuthServiceImplementation.EnsureEmail(admin.Email);
        }

        private static void EnsureLength(string value, int max)
        {
            if (value.Length > max)
                throw new BusinessException($"Insira no máximo {max} caracteres.");
        }

        // Dois cadastros ao mesmo tempo passam os dois pelas consultas; quem barra o segundo é o
        // índice único, e só essas violações viram recusa de regra (D-17).
        private static T Save<T>(Func<T> save)
        {
            try
            {
                return save();
            }
            catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("UQ_Company_cnpj") == true)
            {
                throw new BusinessException(DuplicateCnpjMessage);
            }
            catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("UQ_users_user_name") == true)
            {
                throw new BusinessException(UserAuthServiceImplementation.DuplicateUsernameMessage);
            }
            catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("UQ_User_email") == true)
            {
                throw new BusinessException(UserAuthServiceImplementation.DuplicateEmailMessage);
            }
        }

        #endregion
    }
}
