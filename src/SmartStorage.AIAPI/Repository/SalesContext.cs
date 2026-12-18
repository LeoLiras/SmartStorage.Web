using SmartStorage_Shared.Model;
using System.Globalization;
using System.Text;

namespace SmartStorage.AIAPI.Repository
{
    public record SaleLine(DateTime Date, string Product, string Shelf, int Quantity, decimal Total);

    /// <summary>
    /// As vendas que a IA recebe (RF-33, D-43). Só entra o que o SaleLine tem: nenhum ID,
    /// colaborador ou outro dado pessoal chega ao provedor.
    /// </summary>
    public static class SalesContext
    {
        public const int MaxSales = 100;

        // Líquido de devolução e sem a venda totalmente devolvida, como na listagem e nos relatórios (RN-21).
        // O SalId desempata as vendas do carrinho, gravadas com a mesma data.
        public static IQueryable<SaleLine> MostRecent(this IQueryable<Sale> sales)
            => sales
                .Where(s => s.SalQntd > s.SalReturnedQntd)
                .OrderByDescending(s => s.SalDateSale)
                .ThenByDescending(s => s.SalId)
                .Take(MaxSales)
                .Select(s => new SaleLine(
                    s.SalDateSale,
                    s.Enter.Product.ProName,
                    s.Enter.Shelf.SheName,
                    s.SalQntd - s.SalReturnedQntd,
                    s.SalPrice * (s.SalQntd - s.SalReturnedQntd)));

        // Cultura invariante: a vírgula decimal do pt-BR se confundiria com o separador de colunas.
        public static string ToCsv(IEnumerable<SaleLine> sales)
        {
            var csv = new StringBuilder("Data,Produto,Prateleira,Quantidade,Total\n");

            foreach (var sale in sales)
                csv.Append(CultureInfo.InvariantCulture,
                    $"{sale.Date:yyyy-MM-dd},{Escape(sale.Product)},{Escape(sale.Shelf)},{sale.Quantity},{sale.Total:0.00}\n");

            return csv.ToString();
        }

        private static string Escape(string text)
            => text.IndexOfAny([',', '"', '\r', '\n']) < 0 ? text : $"\"{text.Replace("\"", "\"\"")}\"";
    }
}
