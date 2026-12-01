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
