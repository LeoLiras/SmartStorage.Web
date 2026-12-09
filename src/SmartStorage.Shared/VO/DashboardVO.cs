namespace SmartStorage_Shared.VO
{
    /// <summary>
    /// Os números do dashboard do Insights, já agregados na ReportsAPI. Os de venda são do mês
    /// e do ano escolhidos; os de estoque são o retrato de agora, porque o saldo só existe no
    /// presente. Valores e quantidades de venda são líquidos de devolução (RN-30).
    /// </summary>
    public class DashboardVO
    {
        public int Year { get; set; }

        public int Month { get; set; }

        public decimal Revenue { get; set; }

        // Nulo quando o mês anterior não faturou: não há base para a variação.
        public decimal? RevenueChange { get; set; }

        public int Units { get; set; }

        public int SalesCount { get; set; }

        public decimal AverageTicket { get; set; }

        // Só das vendas com custo; nulo quando nenhuma venda do mês tem custo.
        public decimal? GrossMargin { get; set; }

        // Vendas do mês sem custo, fora da margem.
        public int SalesWithoutCost { get; set; }

        public decimal StockValue { get; set; }

        // Produtos com saldo e sem custo médio, fora do valor do estoque e do capital parado.
        public int ProductsWithoutCost { get; set; }

        public int ProductsBelowMinimum { get; set; }

        public decimal? AverageOccupancy { get; set; }

        public List<DashboardDayVO> DailySales { get; set; } = new();

        public List<DashboardProductVO> TopProductsByUnits { get; set; } = new();

        public List<DashboardProductVO> TopProductsByRevenue { get; set; } = new();

        public decimal OtherProductsRevenue { get; set; }

        public List<DashboardMonthVO> MonthlySales { get; set; } = new();

        public List<DashboardShelfVO> ShelfOccupancy { get; set; } = new();

        public List<DashboardCoverageVO> Coverage { get; set; } = new();

        public List<DashboardProductVO> IdleCapital { get; set; } = new();
    }
}
