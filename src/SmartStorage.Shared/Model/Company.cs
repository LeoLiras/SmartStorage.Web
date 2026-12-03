using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SmartStorage_Shared.Model;

[Table("Company", Schema = "dbo")]
public partial class Company
{
    // A empresa do seed, que recebe os dados de antes das empresas.
    public const int DefaultCompanyId = 1;

    [Key]
    public int ComId { get; set; }

    [Required(ErrorMessage = "O nome da empresa é obrigatório.")]
    [StringLength(120, ErrorMessage = "Insira no máximo 120 caracteres.")]
    public string ComName { get; set; }

    // Só os 14 caracteres, sem pontuação, para o índice único não aceitar o mesmo CNPJ
    // escrito de dois jeitos.
    [Required(ErrorMessage = "O CNPJ da empresa é obrigatório.")]
    [StringLength(14, MinimumLength = 14)]
    public string ComCnpj { get; set; }

    public DateTime ComDateRegister { get; set; }

    // Empresa não é excluída, só desativada.
    public bool ComActive { get; set; } = true;
}
