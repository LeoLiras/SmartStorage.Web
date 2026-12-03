namespace SmartStorage.Shared.Validation
{
    public static class CnpjPolicy
    {
        public const int Length = 14;

        private static readonly int[] FirstDigitWeights = [5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];

        private static readonly int[] SecondDigitWeights = [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];

        /// <summary>
        /// Confere os dois dígitos verificadores de um CNPJ sem pontuação. Aceita também o
        /// CNPJ alfanumérico da Receita (IN RFB 2.229/2024), emitido desde julho de 2026: as
        /// doze primeiras posições podem ter letras maiúsculas, que valem o código ASCII
        /// menos 48, e com isso o cálculo do CNPJ só de números continua o mesmo.
        /// </summary>
        public static bool IsValid(string cnpj)
        {
            if (cnpj is null || cnpj.Length != Length)
                return false;

            for (var i = 0; i < Length; i++)
            {
                var c = cnpj[i];
                var allowed = char.IsAsciiDigit(c) || (i < 12 && char.IsAsciiLetterUpper(c));

                if (!allowed)
                    return false;
            }

            // A sequência repetida passa na conta dos dígitos, mas não é um CNPJ.
            if (cnpj.All(c => c == cnpj[0]))
                return false;

            return CheckDigit(cnpj, FirstDigitWeights) == cnpj[12] - '0'
                && CheckDigit(cnpj, SecondDigitWeights) == cnpj[13] - '0';
        }

        private static int CheckDigit(string cnpj, int[] weights)
        {
            var sum = 0;

            for (var i = 0; i < weights.Length; i++)
                sum += (cnpj[i] - '0') * weights[i];

            var rest = sum % 11;

            return rest < 2 ? 0 : 11 - rest;
        }
    }
}
