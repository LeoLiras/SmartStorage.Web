using SmartStorage.Shared.Validation;

namespace SmartStorage.Blazor.Utils.Globalization
{
    public static class CnpjText
    {
        #region Methods

        /// <summary>
        /// O CNPJ como a API o recebe: sem pontuação e com as letras do alfanumérico em maiúsculas.
        /// </summary>
        public static string Normalize(string cnpj)
            => string.Concat((cnpj ?? string.Empty).Where(char.IsLetterOrDigit)).ToUpperInvariant();

        public static string Format(string cnpj)
            => cnpj?.Length == CnpjPolicy.Length
                ? $"{cnpj[..2]}.{cnpj[2..5]}.{cnpj[5..8]}/{cnpj[8..12]}-{cnpj[12..]}"
                : cnpj;

        #endregion
    }
}
