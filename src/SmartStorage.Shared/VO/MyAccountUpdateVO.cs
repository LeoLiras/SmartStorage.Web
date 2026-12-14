using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SmartStorage.Shared.VO
{
    public partial class MyAccountUpdateVO
    {
        [Required(ErrorMessage = "O nome completo é obrigatório.")]
        [StringLength(120, ErrorMessage = "Insira no máximo 120 caracteres.")]
        public string FullName { get; set; }

        [Required(ErrorMessage = "A senha atual é obrigatória.")]
        public string CurrentPassword { get; set; }

        // Opcional: vazio altera só o nome.
        public string NewPassword { get; set; }

        // Opcional: vazio mantém o e-mail. O novo só vale depois de confirmado (RF-38). Nulo não
        // vai no JSON, para a tela que não mexe no e-mail mandar o mesmo corpo de antes.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Email { get; set; }
    }
}
