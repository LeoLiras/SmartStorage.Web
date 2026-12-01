using System;

namespace SmartStorage.Shared.Validation
{
    public static class SaleDatePolicy
    {
        public const string FutureMessage = "A data da venda não pode ser futura.";

        public const string PreviousMonthMessage = "A data da venda não pode ser de um mês anterior ao corrente.";

        /// <summary>
        /// O primeiro dia em que uma venda nova pode ser lançada: o dia 1º do mês corrente.
        /// No próprio dia 1º, o dia anterior também vale, para a venda esquecida na virada do mês.
        /// </summary>
        public static DateTime FirstAllowedDate(DateTime today)
        {
            today = today.Date;

            return today.Day == 1 ? today.AddDays(-1) : today.AddDays(1 - today.Day);
        }

        /// <param name="today">Hoje pelo relógio do servidor; recebido por parâmetro para a regra ser testável.</param>
        /// <returns>O motivo da recusa, ou null quando a data pode ser gravada.</returns>
        public static string Validate(DateTime dateSale, DateTime today)
        {
            if (dateSale.Date > today.Date)
                return FutureMessage;

            if (dateSale.Date < FirstAllowedDate(today))
                return PreviousMonthMessage;

            return null;
        }
    }
}
