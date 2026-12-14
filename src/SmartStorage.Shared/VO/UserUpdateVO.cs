using SmartStorage.Shared.Enum;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SmartStorage.Shared.VO
{
    // Sem senha: a que o administrador define tem rota própria.
    public partial class UserUpdateVO
    {
        [Required(ErrorMessage = "O nome completo é obrigatório.")]
        [StringLength(120, ErrorMessage = "Insira no máximo 120 caracteres.")]
        public string FullName { get; set; }

        [EnumDataType(typeof(TipoUsuario), ErrorMessage = "Tipo de usuário inválido.")]
        public TipoUsuario Type { get; set; }

        // Opcional: vazio mantém o e-mail. O novo só vale depois de confirmado (RF-38). Nulo não
        // vai no JSON, para a tela que não mexe no e-mail mandar o mesmo corpo de antes.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Email { get; set; }
    }
}
