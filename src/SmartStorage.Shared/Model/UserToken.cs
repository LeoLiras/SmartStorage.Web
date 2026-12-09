using SmartStorage.Shared.Enum;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SmartStorage_Shared.Model;

/// <summary>
/// Um link enviado por e-mail, de confirmação do endereço ou de redefinição de senha. O token
/// em si só existe no link; aqui fica o hash SHA-256 dele, em hexadecimal (RN-36), para quem
/// lê o banco não conseguir usar o link.
/// </summary>
[Table("UserToken", Schema = "dbo")]
public class UserToken
{
    [Key]
    public long UtkId { get; set; }

    public long UtkUseId { get; set; }

    public TipoTokenUsuario UtkType { get; set; }

    [Required]
    [StringLength(64, MinimumLength = 64)]
    public string UtkHash { get; set; }

    public DateTime UtkCreatedAt { get; set; }

    public DateTime UtkExpiresAt { get; set; }

    // Nulo enquanto o link não foi usado; o uso é único.
    public DateTime? UtkUsedAt { get; set; }
}
