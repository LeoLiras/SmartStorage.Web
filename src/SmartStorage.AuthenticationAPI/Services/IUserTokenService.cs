using SmartStorage.Shared.Enum;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Services
{
    public interface IUserTokenService
    {
        /// <summary>
        /// Gera o token que vai no link do e-mail e grava só o hash dele. O token devolvido não
        /// fica guardado em lugar nenhum. Os links anteriores do mesmo tipo deixam de valer.
        /// </summary>
        string IssueUserToken(long userId, TipoTokenUsuario type);

        /// <summary>
        /// Usa o token do link: devolve o registro, já marcado como usado, ou nulo se ele não
        /// existe, é de outro tipo, venceu ou já foi usado. Os quatro casos devolvem o mesmo
        /// nulo, para a resposta não contar qual deles foi.
        /// </summary>
        UserToken? ConsumeUserToken(string token, TipoTokenUsuario type);
    }
}
