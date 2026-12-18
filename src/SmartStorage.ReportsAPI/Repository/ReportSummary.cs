using SmartStorage.ReportsAPI.Services.IServices;
using SmartStorage_Shared.Model;
using System.Globalization;
using System.Text;

namespace SmartStorage.ReportsAPI.Repository
{
    /// <summary>
    /// O resumo do mês escrito pela IA (RF-31, D-44). As vendas chegam já recortadas pelo
    /// ReportPeriod, e só os totais vão na pergunta: a IA redige, não faz conta.
    /// </summary>
    public static class ReportSummary
    {
        // Os produtos além destes vão somados, para a pergunta caber no contexto do Ollama.
        public const int MaxProducts = 30;

        private static readonly CultureInfo PtBr = new("pt-BR");

        /// <summary>
        /// O resumo, ou nulo quando a IA falha, passa do prazo ou responde vazio: o relatório
        /// não depende dela para sair.
        /// </summary>
        public static async Task<string?> Generate(IAiService aiService, ILogger logger, IReadOnlyCollection<Sale> sales, int year, int month)
        {
            try
            {
                var summary = await aiService.AskAI(Question(sales, year, month));

                return string.IsNullOrWhiteSpace(summary) ? null : summary.Trim();
            }
            catch (Exception ex)
            {
                // O PDF não avisa que ficou sem o resumo, então o log é o único rastro.
                logger.LogWarning(ex, "Relatório de {Month:00}/{Year} sem o resumo da IA", month, year);

                return null;
            }
        }

        public static string Question(IReadOnlyCollection<Sale> sales, int year, int month)
        {
            var products = sales
                .GroupBy(s => s.Enter.Product.ProName)
                .Select(g => (Name: g.Key, Units: g.Sum(Units), Revenue: g.Sum(Revenue)))
                .OrderByDescending(p => p.Revenue)
                .ThenBy(p => p.Name)
                .ToList();

            // Vai pronto porque um modelo pequeno chama de mais vendido o primeiro da lista.
            var mostUnits = products.OrderByDescending(p => p.Units).First();

            // A AIAPI acrescenta o contexto dela, dos últimos 12 meses, depois da pergunta.
            var question = new StringBuilder()
                .Append($"Escreva o resumo das vendas de {month:00}/{year} para um relatório gerencial, em um parágrafo de texto corrente, ")
                .Append("sem título, tópicos, tabelas, saudação nem formatação Markdown. ")
                .Append("Use somente os totais do mês listados a seguir, que já estão calculados e são líquidos de devolução, ")
                .Append("sem comparar com outros meses: ignore os dados de outros períodos que vierem depois deles.\n\n")
                .Append($"Vendas: {sales.Count}\n")
                .Append($"Unidades vendidas: {sales.Sum(Units)}\n")
                .Append($"Faturamento: {Money(sales.Sum(Revenue))}\n")
                .Append($"Produto de maior faturamento: {products[0].Name}\n")
                .Append($"Produto com mais unidades vendidas: {mostUnits.Name}\n\n")
                .Append("Por produto, do maior faturamento para o menor:\n");

            foreach (var product in products.Take(MaxProducts))
                question.Append($"- {product.Name}: {product.Units} unidades, {Money(product.Revenue)}\n");

            var others = products.Skip(MaxProducts).ToList();

            if (others.Count > 0)
                question.Append($"- Outros ({others.Count} produtos): {others.Sum(p => p.Units)} unidades, {Money(others.Sum(p => p.Revenue))}\n");

            return question.ToString();
        }

        private static int Units(Sale sale) => sale.SalQntd - sale.SalReturnedQntd;

        private static decimal Revenue(Sale sale) => sale.SalPrice * Units(sale);

        private static string Money(decimal value) => $"R$ {value.ToString("N2", PtBr)}";
    }
}
