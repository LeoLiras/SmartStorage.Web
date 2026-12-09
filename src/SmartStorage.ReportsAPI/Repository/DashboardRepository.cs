using Microsoft.EntityFrameworkCore;
using SmartStorage.ReportsAPI.Repository.IRepository;
using SmartStorage_API.Model.Context;
using SmartStorage_Shared.Model;
using SmartStorage_Shared.VO;

namespace SmartStorage.ReportsAPI.Repository
{
    /// <summary>
    /// O dashboard do Insights. <see cref="GetDashboard"/> lê do banco só as colunas que as
    /// contas usam; as contas são estáticas, sem banco e sem relógio, para os testes rodarem em
    /// memória.
    /// </summary>
    public class DashboardRepository : IDashboardRepository
    {
        #region Properties

        public const int CoverageWindowDays = 30;

        public const int TopProductsByUnitsCount = 10;

        public const int TopProductsByRevenueCount = 5;

        public const int CoverageCount = 10;

        public const int IdleCapitalCount = 10;

        private readonly SmartStorageContext _context;

        #endregion

        #region Constructors

        public DashboardRepository(SmartStorageContext context)
        {
            _context = context;
        }

        #endregion

        #region Methods

        /// <summary>
        /// Lê as vendas, os produtos e as prateleiras e monta o dashboard do mês e do ano
        /// escolhidos. Mês sem vendas não é recusado: as vendas saem zeradas e o estoque aparece.
        /// </summary>
        public async Task<DashboardVO> GetDashboard(int year, int month, DateTime today)
        {
            // Projeção em vez de Include: o Include traria a imagem de cada produto.
            var sales = await SalesNeeded(_context.Sales.AsNoTracking(), year, month, today)
                .Select(s => new Sale
                {
                    SalDateSale = s.SalDateSale,
                    SalQntd = s.SalQntd,
                    SalReturnedQntd = s.SalReturnedQntd,
                    SalPrice = s.SalPrice,
                    SalCusto = s.SalCusto,
                    Enter = new Enter
                    {
                        EntProId = s.Enter.EntProId,
                        Product = new Product { ProId = s.Enter.Product.ProId, ProName = s.Enter.Product.ProName },
                    },
                })
                .ToListAsync();

            var products = await _context.Products
                .AsNoTracking()
                .Select(p => new Product
                {
                    ProId = p.ProId,
                    ProName = p.ProName,
                    ProQntd = p.ProQntd,
                    ProCusto = p.ProCusto,
                    ProMinimumStock = p.ProMinimumStock,
                    Enters = p.Enters.Select(e => new Enter { EntQntd = e.EntQntd }).ToList(),
                })
                .ToListAsync();

            var shelves = await _context.Shelves
                .AsNoTracking()
                .Select(s => new Shelf
                {
                    SheName = s.SheName,
                    SheVolume = s.SheVolume,
                    Enters = s.Enters
                        .Select(e => new Enter { EntQntd = e.EntQntd, Product = new Product { ProVolume = e.Product.ProVolume } })
                        .ToList(),
                })
                .ToListAsync();

            return Build(year, month, today, sales, products, shelves);
        }

        /// <summary>
        /// Monta o dashboard inteiro a partir do que já foi lido: os indicadores e as séries de
        /// venda do mês e do ano escolhidos, e os de estoque como estão hoje. As vendas precisam
        /// cobrir o que <see cref="SalesNeeded"/> seleciona.
        /// </summary>
        public static DashboardVO Build(int year, int month, DateTime today, IEnumerable<Sale> sales, IEnumerable<Product> products, IEnumerable<Shelf> shelves)
        {
            var allSales = sales.ToList();
            var monthSales = allSales.Where(s => IsIn(s, year, month)).ToList();
            var previous = new DateTime(year, month, 1).AddMonths(-1);
            var previousRevenue = Revenue(allSales.Where(s => IsIn(s, previous.Year, previous.Month)));
            var revenue = Revenue(monthSales);
            var salesCount = monthSales.Count(s => Net(s) > 0);
            var productList = products.ToList();
            var occupancy = ShelfOccupancy(shelves);
            var byRevenue = ProductsByRevenue(monthSales);

            return new DashboardVO
            {
                Year = year,
                Month = month,
                Revenue = revenue,
                RevenueChange = previousRevenue > 0 ? (revenue - previousRevenue) / previousRevenue * 100 : null,
                Units = monthSales.Sum(Net),
                SalesCount = salesCount,
                AverageTicket = salesCount > 0 ? revenue / salesCount : 0,
                GrossMargin = GrossMargin(monthSales),
                SalesWithoutCost = SalesWithoutCost(monthSales),
                StockValue = IdleCapital(productList, int.MaxValue).Sum(p => p.Value),
                ProductsWithoutCost = ProductsWithoutCost(productList),
                ProductsBelowMinimum = ProductsBelowMinimum(productList),
                AverageOccupancy = occupancy.Count > 0 ? occupancy.Average(s => s.Occupancy) : null,
                DailySales = DailySales(monthSales, year, month),
                TopProductsByUnits = TopProductsByUnits(monthSales, TopProductsByUnitsCount),
                TopProductsByRevenue = byRevenue.Take(TopProductsByRevenueCount).ToList(),
                OtherProductsRevenue = byRevenue.Skip(TopProductsByRevenueCount).Sum(p => p.Value),
                MonthlySales = MonthlySales(allSales, year),
                ShelfOccupancy = occupancy,
                Coverage = Coverage(productList, allSales, today, CoverageCount),
                IdleCapital = IdleCapital(productList, IdleCapitalCount),
            };
        }

        /// <summary>
        /// Quantidade líquida da venda: o vendido menos o já devolvido.
        /// </summary>
        public static int Net(Sale sale) => sale.SalQntd - sale.SalReturnedQntd;

        /// <summary>
        /// Faturamento líquido de devolução: o preço gravado na venda vezes a quantidade líquida,
        /// somado entre as vendas.
        /// </summary>
        public static decimal Revenue(IEnumerable<Sale> sales) => sales.Sum(s => s.SalPrice * Net(s));

        /// <summary>
        /// Margem bruta líquida de devolução: preço menos custo gravados na venda, vezes a
        /// quantidade líquida, só das vendas com custo. O custo médio de hoje reescreveria a
        /// margem das vendas antigas, então a venda sem custo fica fora em vez de ganhar um (RN-41).
        /// Nulo quando nenhuma venda do mês tem custo: zero diria que não houve margem.
        /// </summary>
        public static decimal? GrossMargin(IEnumerable<Sale> monthSales)
        {
            var withCost = monthSales.Where(s => s.SalCusto is not null && Net(s) > 0).ToList();

            return withCost.Count > 0 ? withCost.Sum(s => (s.SalPrice - s.SalCusto.GetValueOrDefault()) * Net(s)) : null;
        }

        /// <summary>
        /// Quantas vendas do mês ficam fora da margem por não terem custo. Na mesma base do
        /// número de vendas: a totalmente devolvida não conta, porque não pesaria na margem.
        /// </summary>
        public static int SalesWithoutCost(IEnumerable<Sale> monthSales)
            => monthSales.Count(s => s.SalCusto is null && Net(s) > 0);

        /// <summary>
        /// Saldo total do produto: o depósito mais todas as prateleiras.
        /// </summary>
        public static int StockOf(Product product) => product.ProQntd + (product.Enters?.Sum(e => e.EntQntd) ?? 0);

        /// <summary>
        /// Faturamento e unidades de cada dia do mês, com zero onde não houve venda, para as
        /// barras não pularem dias.
        /// </summary>
        public static List<DashboardDayVO> DailySales(IEnumerable<Sale> monthSales, int year, int month)
        {
            var byDay = monthSales.ToLookup(s => s.SalDateSale.Day);

            return Enumerable.Range(1, DateTime.DaysInMonth(year, month))
                .Select(day => new DashboardDayVO
                {
                    Day = day,
                    Revenue = Revenue(byDay[day]),
                    Units = byDay[day].Sum(Net),
                })
                .ToList();
        }

        /// <summary>
        /// Os produtos que mais venderam em unidades líquidas, até <paramref name="take"/>; quem
        /// teve tudo devolvido fica fora. Empate desempata pelo nome.
        /// </summary>
        public static List<DashboardProductVO> TopProductsByUnits(IEnumerable<Sale> monthSales, int take)
            => ByProduct(monthSales)
                .Where(p => p.Units > 0)
                .OrderByDescending(p => p.Units)
                .ThenBy(p => p.Product)
                .Take(take)
                .ToList();

        /// <summary>
        /// Todos os produtos que faturaram no mês, do maior faturamento para o menor; a pizza
        /// usa os cinco primeiros e soma o resto em "Outros".
        /// </summary>
        public static List<DashboardProductVO> ProductsByRevenue(IEnumerable<Sale> monthSales)
            => ByProduct(monthSales)
                .Where(p => p.Value > 0)
                .OrderByDescending(p => p.Value)
                .ThenBy(p => p.Product)
                .ToList();

        /// <summary>
        /// Faturamento, unidades vendidas e unidades devolvidas de cada mês do ano que teve venda.
        /// A devolução conta no mês da venda, inclusive a da venda totalmente devolvida, para não
        /// subcontar as devoluções; nas vendidas ela soma zero, como fica fora da listagem (RN-21).
        /// </summary>
        public static List<DashboardMonthVO> MonthlySales(IEnumerable<Sale> sales, int year)
            => sales
                .Where(s => s.SalDateSale.Year == year)
                .GroupBy(s => s.SalDateSale.Month)
                .OrderBy(g => g.Key)
                .Select(g => new DashboardMonthVO
                {
                    Month = g.Key,
                    Revenue = Revenue(g),
                    SoldUnits = g.Sum(Net),
                    ReturnedUnits = g.Sum(s => s.SalReturnedQntd),
                })
                .ToList();

        /// <summary>
        /// Ocupação de cada prateleira em %, da mais cheia para a mais vazia: volume usado sobre
        /// o teto útil, pela mesma conta do <see cref="ShelfVO.Occupancy"/>. Prateleira sem
        /// volume não tem teto e fica fora.
        /// </summary>
        public static List<DashboardShelfVO> ShelfOccupancy(IEnumerable<Shelf> shelves)
            => shelves
                .Select(s => new
                {
                    s.SheName,
                    Shelf = new ShelfVO
                    {
                        Volume = s.SheVolume,
                        UsedVolume = s.Enters?.Sum(e => e.EntQntd * (e.Product?.ProVolume ?? 0)) ?? 0,
                    },
                })
                .Where(s => s.Shelf.Occupancy is not null)
                .Select(s => new DashboardShelfVO { Shelf = s.SheName, Occupancy = s.Shelf.Occupancy.GetValueOrDefault() })
                .OrderByDescending(s => s.Occupancy)
                .ThenBy(s => s.Shelf)
                .ToList();

        /// <summary>
        /// Os produtos mais perto de acabar, até <paramref name="take"/>: dias de cobertura é o
        /// saldo total dividido pela média diária de unidades líquidas vendidas nos últimos 30
        /// dias, de hoje até 29 dias antes. Produto sem venda na janela fica fora, porque não está
        /// perto de acabar; o que vendeu e está sem saldo entra com zero dias.
        /// </summary>
        public static List<DashboardCoverageVO> Coverage(IEnumerable<Product> products, IEnumerable<Sale> sales, DateTime today, int take)
        {
            var start = today.Date.AddDays(-(CoverageWindowDays - 1));
            var end = today.Date.AddDays(1);

            var soldByProduct = sales
                .Where(s => s.SalDateSale >= start && s.SalDateSale < end)
                .GroupBy(s => s.Enter.EntProId)
                .ToDictionary(g => g.Key, g => g.Sum(Net));

            return products
                .Select(p => new { Product = p, Sold = soldByProduct.GetValueOrDefault(p.ProId) })
                .Where(p => p.Sold > 0)
                .Select(p => new DashboardCoverageVO
                {
                    Product = p.Product.ProName,
                    Stock = StockOf(p.Product),
                    MinimumStock = p.Product.ProMinimumStock,
                    Days = StockOf(p.Product) / ((decimal)p.Sold / CoverageWindowDays),
                })
                .OrderBy(p => p.Days)
                .ThenBy(p => p.Product)
                .Take(take)
                .ToList();
        }

        /// <summary>
        /// Os produtos com maior valor em estoque a custo médio (saldo total × custo), até
        /// <paramref name="take"/>. Produto sem custo ou sem saldo fica fora; o valor do estoque
        /// do dashboard é a soma desta lista sem limite.
        /// </summary>
        public static List<DashboardProductVO> IdleCapital(IEnumerable<Product> products, int take)
            => products
                .Where(p => p.ProCusto is not null && StockOf(p) > 0)
                .Select(p => new DashboardProductVO
                {
                    Product = p.ProName,
                    Units = StockOf(p),
                    Value = StockOf(p) * p.ProCusto.GetValueOrDefault(),
                })
                .OrderByDescending(p => p.Value)
                .ThenBy(p => p.Product)
                .Take(take)
                .ToList();

        /// <summary>
        /// Quantos produtos têm saldo mas não têm custo médio, e por isso ficam fora do valor do
        /// estoque e do capital parado.
        /// </summary>
        public static int ProductsWithoutCost(IEnumerable<Product> products)
            => products.Count(p => p.ProCusto is null && StockOf(p) > 0);

        /// <summary>
        /// Quantos produtos estão com o saldo total abaixo do estoque mínimo. Mínimo zero
        /// desativa o alerta, e aqui também: o produto não tem mínimo a cruzar.
        /// </summary>
        public static int ProductsBelowMinimum(IEnumerable<Product> products)
            => products.Count(p => p.ProMinimumStock > 0 && StockOf(p) < p.ProMinimumStock);

        /// <summary>
        /// As vendas que o dashboard usa: as do ano escolhido, as do mês anterior a ele (que
        /// pode ser dezembro do ano anterior) e as dos últimos 30 dias até hoje, para a
        /// cobertura. Sobre IQueryable para o EF traduzir a mesma expressão que os testes rodam
        /// em memória.
        /// </summary>
        public static IQueryable<Sale> SalesNeeded(IQueryable<Sale> sales, int year, int month, DateTime today)
        {
            var yearStart = new DateTime(year, 1, 1);
            var yearEnd = yearStart.AddYears(1);
            var previousStart = new DateTime(year, month, 1).AddMonths(-1);
            var previousEnd = previousStart.AddMonths(1);
            var windowStart = today.Date.AddDays(-(CoverageWindowDays - 1));
            var windowEnd = today.Date.AddDays(1);

            return sales.Where(s =>
                (s.SalDateSale >= yearStart && s.SalDateSale < yearEnd)
                || (s.SalDateSale >= previousStart && s.SalDateSale < previousEnd)
                || (s.SalDateSale >= windowStart && s.SalDateSale < windowEnd));
        }

        /// <summary>
        /// Se a venda é do mês e do ano informados.
        /// </summary>
        private static bool IsIn(Sale sale, int year, int month)
            => sale.SalDateSale.Year == year && sale.SalDateSale.Month == month;

        /// <summary>
        /// Agrupa as vendas por produto, com as unidades líquidas e o faturamento de cada um.
        /// </summary>
        private static IEnumerable<DashboardProductVO> ByProduct(IEnumerable<Sale> sales)
            => sales
                .GroupBy(s => s.Enter.Product.ProName)
                .Select(g => new DashboardProductVO
                {
                    Product = g.Key,
                    Units = g.Sum(Net),
                    Value = Revenue(g),
                });

        #endregion
    }
}
