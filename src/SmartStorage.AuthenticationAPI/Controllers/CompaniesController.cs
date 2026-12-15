using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartStorage.AuthenticationAPI.Services;
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.VO;

namespace SmartStorage.AuthenticationAPI.Controllers
{
    [ApiVersion($"{Utils.Utils.apiVersion}")]
    [Route("api/[controller]/v{version:apiVersion}")]
    [ApiController]
    [Authorize(Roles = Role.GeneralAdmin)]
    public class CompaniesController : ControllerBase
    {
        #region Propriedades

        private readonly ICompanyService _companyService;

        #endregion

        #region Construtores

        public CompaniesController(ICompanyService companyService)
        {
            _companyService = companyService;
        }

        #endregion

        #region Métodos

        [HttpGet]
        public IActionResult FindAllCompanies()
        {
            return Ok(CompanyVO.ParseList(_companyService.FindAllCompanies()));
        }

        [HttpGet("{companyId}")]
        public IActionResult FindCompanyById(int companyId)
        {
            return Ok(CompanyVO.Parse(_companyService.FindCompanyById(companyId)));
        }

        [HttpPost]
        public IActionResult CreateNewCompany([FromBody] CompanyCreateVO data)
        {
            return Ok(CompanyVO.Parse(_companyService.CreateNewCompany(data)));
        }

        [HttpPut("{companyId}")]
        public IActionResult UpdateCompany(int companyId, [FromBody] CompanyUpdateVO data)
        {
            return Ok(CompanyVO.Parse(_companyService.UpdateCompany(companyId, data)));
        }

        [HttpPatch("{companyId}/active")]
        public IActionResult SetCompanyActive(int companyId, [FromBody] CompanyActiveVO data)
        {
            return Ok(CompanyVO.Parse(_companyService.SetCompanyActive(companyId, data)));
        }

        [HttpGet("{companyId}/admins")]
        public IActionResult FindCompanyAdmins(int companyId)
        {
            return Ok(UserAccountVO.ParseList(_companyService.FindCompanyAdmins(companyId)));
        }

        [HttpPost("{companyId}/admins")]
        public IActionResult CreateNewCompanyAdmin(int companyId, [FromBody] CompanyAdminVO data)
        {
            return Ok(UserAccountVO.Parse(_companyService.CreateNewCompanyAdmin(companyId, data)));
        }

        #endregion
    }
}
