using SmartStorage_Shared.HypermediaSupport;
using SmartStorage_Shared.Model;

namespace SmartStorage.Shared.VO
{
    // Só sai da API, como o UserAccountVO: o que entra é o CompanyCreateVO e o CompanyUpdateVO.
    public partial class CompanyVO : ISupportHyperMedia
    {
        public int Id { get; set; }

        public string Name { get; set; }

        public string Cnpj { get; set; }

        public DateTime DateRegister { get; set; }

        public bool Active { get; set; }

        public List<HyperMediaLink> Links { get; set; } = new List<HyperMediaLink>();

        public static CompanyVO Parse(Company origin)
        {
            if (origin == null)
                return null;

            return new CompanyVO
            {
                Id = origin.ComId,
                Name = origin.ComName,
                Cnpj = origin.ComCnpj,
                DateRegister = origin.ComDateRegister,
                Active = origin.ComActive
            };
        }

        public static List<CompanyVO> ParseList(List<Company> origin)
        {
            if (origin == null)
                return null;

            return origin.Select(item => Parse(item)).ToList();
        }
    }
}
