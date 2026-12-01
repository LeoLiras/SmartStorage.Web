using SmartStorage.Shared.Validation;
using SmartStorage_Shared.Model;

namespace SmartStorage.ReportsAPI.Repository
{
    public record MonthTotal(int Month, decimal Total);

    public record ProductQuantity(string Product, int Quantity);

    /// <summary>
    /// O recorte dos relatórios, sem ler o relógio: quem chama diz o mês e o ano. Sobre
    /// IQueryable para o EF traduzir a mesma expressão que os testes rodam em memória.
    /// </summary>
    public static class ReportPeriod
    {
        public const string PartialPeriodMessage = "Período inválido: informe mês e ano.";

        public const string InvalidMonthMessage = "Mês inválido: informe de 1 a 12.";

        /// <summary>
        /// O mês e o ano pedidos na query, ou o mês corrente quando nenhum dos dois vem.
        /// O ano não tem limite: ano sem vendas cai no aviso de mês sem vendas.
        /// </summary>
        public static (int Year, int Month) Resolve(int? month, int? year, DateTime today)
        {
            if (month is null && year is null)
                return (today.Year, today.Month);

            if (month is null || year is null)
                throw new BusinessException(PartialPeriodMessage);

            if (month < 1 || month > 12)
                throw new BusinessException(InvalidMonthMessage);

            return (year.Value, month.Value);
        }

        public static string NoSalesMessage(int year, int month) => $"Não há vendas em {month:00}/{year}.";

        // A venda totalmente devolvida fica fora, como na listagem de vendas (RN-30).
        public static IQueryable<Sale> InMonth(this IQueryable<Sale> sales, int year, int month)
            => sales.Where(s => s.SalDateSale.Year == year && s.SalDateSale.Month == month && s.SalQntd > s.SalReturnedQntd);

        public static IQueryable<MonthTotal> MonthlyTotals(this IQueryable<Sale> sales, int year)
            => sales
                .Where(s => s.SalDateSale.Year == year)
                .GroupBy(s => s.SalDateSale.Month)
                .OrderBy(g => g.Key)
                .Select(g => new MonthTotal(g.Key, g.Sum(s => s.SalPrice * (s.SalQntd - s.SalReturnedQntd))));

        public static List<ProductQuantity> MostSold(IEnumerable<Sale> sales, int take)
            => sales
                .GroupBy(s => s.Enter.Product.ProName)
                .Select(g => new ProductQuantity(g.Key, g.Sum(s => s.SalQntd - s.SalReturnedQntd)))
                .OrderByDescending(p => p.Quantity)
                .Take(take)
                .ToList();
    }
}
