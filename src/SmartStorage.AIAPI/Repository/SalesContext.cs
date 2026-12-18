using SmartStorage_Shared.Model;
using System.Globalization;
using System.Linq.Expressions;
using System.Text;

namespace SmartStorage.AIAPI.Repository
{
    public record SaleLine(DateTime Date, string Product, string Shelf, int Quantity, decimal Total);

    /// <summary>
    /// O que a IA recebe das vendas (RF-33, D-43). Só entra o que o SaleLine tem: nenhum ID,
    /// colaborador ou outro dado pessoal chega ao provedor.
    /// </summary>
    public static class SalesContext
    {
        public const int MaxSales = 100;

        public const int MonthsInTotals = 12;

        // Com o catálogo inteiro o contexto poderia passar do limite do Ollama, que corta o excesso em silêncio.
        public const int MaxProducts = 30;

        private static readonly Expression<Func<Sale, SaleLine>> ToLine = s => new SaleLine(
            s.SalDateSale,
            s.Enter.Product.ProName,
            s.Enter.Shelf.SheName,
            s.SalQntd - s.SalReturnedQntd,
            s.SalPrice * (s.SalQntd - s.SalReturnedQntd));

        // Líquido de devolução e sem a venda totalmente devolvida, como na listagem e nos relatórios (RN-21).
        // O SalId desempata as vendas do carrinho, gravadas com a mesma data.
        public static IQueryable<SaleLine> MostRecent(this IQueryable<Sale> sales)
            => sales
                .Where(s => s.SalQntd > s.SalReturnedQntd)
                .OrderByDescending(s => s.SalDateSale)
                .ThenByDescending(s => s.SalId)
                .Take(MaxSales)
                .Select(ToLine);

        // Meses inteiros, o corrente e os 11 anteriores, para o total de cada mês bater com o relatório dele.
        public static IQueryable<SaleLine> InTotalsPeriod(this IQueryable<Sale> sales, DateTime today)
        {
            var start = TotalsStart(today);
            var end = start.AddMonths(MonthsInTotals);

            return sales
                .Where(s => s.SalDateSale >= start && s.SalDateSale < end && s.SalQntd > s.SalReturnedQntd)
                .Select(ToLine);
        }

        public static string Build(IEnumerable<SaleLine> mostRecent, IReadOnlyCollection<SaleLine> totalsPeriod, DateTime today)
        {
            var period = string.Create(CultureInfo.InvariantCulture, $"de {TotalsStart(today):yyyy-MM-dd} a {today:yyyy-MM-dd}");

            return $"""
                Dados de vendas em CSV, líquidos de devolução. Os totais já estão calculados.

                Totais por produto, {period}:
                {ProductTotalsCsv(totalsPeriod)}
                Totais por mês, {period}, só os meses com venda:
                {MonthTotalsCsv(totalsPeriod)}
                As {MaxSales} vendas mais recentes:
                {ToCsv(mostRecent)}
                """;
        }

        // Cultura invariante: a vírgula decimal do pt-BR se confundiria com o separador de colunas.
        public static string ToCsv(IEnumerable<SaleLine> sales)
        {
            var csv = new StringBuilder("Data,Produto,Prateleira,Quantidade,Total\n");

            foreach (var sale in sales)
                csv.Append(CultureInfo.InvariantCulture,
                    $"{sale.Date:yyyy-MM-dd},{Escape(sale.Product)},{Escape(sale.Shelf)},{sale.Quantity},{sale.Total:0.00}\n");

            return csv.ToString();
        }

        public static string ProductTotalsCsv(IEnumerable<SaleLine> sales)
        {
            var products = sales
                .GroupBy(s => s.Product)
                .Select(g => (Name: g.Key, Quantity: g.Sum(s => s.Quantity), Total: g.Sum(s => s.Total)))
                .OrderByDescending(p => p.Total)
                .ThenBy(p => p.Name)
                .ToList();

            var csv = new StringBuilder("Produto,Quantidade,Total\n");

            foreach (var product in products.Take(MaxProducts))
                csv.Append(CultureInfo.InvariantCulture, $"{Escape(product.Name)},{product.Quantity},{product.Total:0.00}\n");

            // Sem esta linha, a soma dos produtos ficaria menor que a dos meses.
            var others = products.Skip(MaxProducts).ToList();

            if (others.Count > 0)
                csv.Append(CultureInfo.InvariantCulture,
                    $"Outros ({others.Count} produtos),{others.Sum(p => p.Quantity)},{others.Sum(p => p.Total):0.00}\n");

            return csv.ToString();
        }

        public static string MonthTotalsCsv(IEnumerable<SaleLine> sales)
        {
            var csv = new StringBuilder("Mês,Quantidade,Total\n");

            foreach (var month in sales.GroupBy(s => new DateTime(s.Date.Year, s.Date.Month, 1)).OrderBy(g => g.Key))
                csv.Append(CultureInfo.InvariantCulture,
                    $"{month.Key:yyyy-MM},{month.Sum(s => s.Quantity)},{month.Sum(s => s.Total):0.00}\n");

            return csv.ToString();
        }

        private static DateTime TotalsStart(DateTime today)
            => new DateTime(today.Year, today.Month, 1).AddMonths(1 - MonthsInTotals);

        private static string Escape(string text)
            => text.IndexOfAny([',', '"', '\r', '\n']) < 0 ? text : $"\"{text.Replace("\"", "\"\"")}\"";
    }
}
