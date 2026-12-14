using SmartStorage.Shared.Enum;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SmartStorage_Shared.Model;

[Table("User", Schema = "dbo")]
public class User : BaseEntity
{
    [Column("UseUsername")]
    [Required]
    [StringLength(50)]
    public string Username { get; set; } = string.Empty;

    [Column("UseFullName")]
    [Required]
    [StringLength(120)]
    public string FullName { get; set; } = string.Empty;

    [Column("UsePassword")]
    [Required]
    [StringLength(130)]
    public string Password { get; set; } = string.Empty;

    [Column("UseRefreshToken")]
    [StringLength(500)]
    public string RefreshToken { get; set; }

    [Column("UseRefreshTokenExpiryTime")]
    public DateTime? RefreshTokenExpiryTime { get; set; }

    [Column("UseComId")]
    public int UseComId { get; set; }

    [Column("UseType")]
    [Required]
    public TipoUsuario UseType { get; set; }

    [Column("UseActive")]
    public bool UseActive { get; set; } = true;

    // Versão das sessões do usuário: vai no token, e trocá-la no banco invalida
    // todo token emitido antes, mesmo dentro do prazo.
    [Column("UseSessionStamp")]
    public Guid UseSessionStamp { get; set; }

    // Opcional só por causa dos usuários de antes da #29, que continuam entrando sem e-mail.
    [Column("UseEmail")]
    [StringLength(254)]
    public string UseEmail { get; set; }

    [Column("UseEmailConfirmed")]
    public bool UseEmailConfirmed { get; set; }

    [Column("UseEmailConfirmedAt")]
    public DateTime? UseEmailConfirmedAt { get; set; }

    // O endereço novo de uma troca, à espera da confirmação: até lá, o UseEmail continua valendo
    // (RF-38).
    [Column("UsePendingEmail")]
    [StringLength(254)]
    public string UsePendingEmail { get; set; }
}
