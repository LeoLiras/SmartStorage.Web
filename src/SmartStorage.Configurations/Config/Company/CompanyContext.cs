using Microsoft.AspNetCore.Http;
using SmartStorage.Shared.Auth;

namespace SmartStorage.Configurations.Config
{
    public class CompanyContext : ICompanyContext
    {
        #region Propriedades

        private readonly IHttpContextAccessor _httpContextAccessor;

        public int? CompanyId
            => CompanyClaims.TryParseCompanyId(
                _httpContextAccessor.HttpContext?.User.FindFirst(CompanyClaims.CompanyId)?.Value, out var companyId)
                ? companyId
                : null;

        #endregion

        #region Construtores

        public CompanyContext(IHttpContextAccessor httpContextAccessor)
        {
            _httpContextAccessor = httpContextAccessor;
        }

        #endregion
    }
}
