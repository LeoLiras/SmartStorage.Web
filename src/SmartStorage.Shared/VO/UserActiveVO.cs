using System.ComponentModel.DataAnnotations;

namespace SmartStorage.Shared.VO
{
    // O estado desejado, e não um alternar, para repetir a requisição não desfazer a ação.
    public partial class UserActiveVO
    {
        // Anulável para o corpo sem o campo ser recusado: com bool, ele viraria false e desativaria o usuário.
        [Required(ErrorMessage = "Informe se o usuário fica ativo.")]
        public bool? Active { get; set; }
    }
}
