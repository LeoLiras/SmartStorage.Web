using SmartStorage.ReportsAPI.Repository;
using SmartStorage_Shared.Model;

namespace SmartStorage.ReportsAPI.Tests;

public class AgregacoesDoDashboardTests
{
    private static readonly DateTime Hoje = new(2026, 11, 20, 15, 0, 0);

    private static Product Produto(int id, string nome, int deposito = 0, decimal? custo = null, int minimo = 0, params int[] prateleiras)
        => new()
        {
            ProId = id,
            ProName = nome,
            ProQntd = deposito,
            ProCusto = custo,
            ProMinimumStock = minimo,
            Enters = prateleiras.Select(q => new Enter { EntProId = id, EntQntd = q }).ToList(),
        };

    private static Sale Venda(Product produto, DateTime data, int quantidade, int devolvida = 0, decimal preco = 10m, decimal? custo = null)
        => new()
        {
            SalDateSale = data,
            SalQntd = quantidade,
            SalReturnedQntd = devolvida,
            SalPrice = preco,
            SalCusto = custo,
            Enter = new Enter { EntProId = produto.ProId, Product = produto },
        };

    private static readonly Product Martelo = Produto(1, "Martelo", deposito: 10, custo: 5m, prateleiras: 20);
    private static readonly Product Trena = Produto(2, "Trena", deposito: 4, custo: 8m);
    private static readonly Product Luva = Produto(3, "Luva", deposito: 50);

    [Fact]
    public void Indicadores_do_mes_sao_liquidos_de_devolucao()
    {
        var vendas = new[]
        {
            Venda(Martelo, new DateTime(2026, 11, 2), 3),
            Venda(Martelo, new DateTime(2026, 11, 3), 5, devolvida: 2, preco: 20m),
            Venda(Trena, new DateTime(2026, 11, 4), 4, devolvida: 4),
            Venda(Trena, new DateTime(2026, 10, 30), 7),
        };

        var dashboard = DashboardRepository.Build(2026, 11, Hoje, vendas, new[] { Martelo, Trena }, Array.Empty<Shelf>());

        // 3 x 10 + (5 - 2) x 20; a venda totalmente devolvida não conta nem no número de vendas.
        Assert.Equal(90m, dashboard.Revenue);
        Assert.Equal(6, dashboard.Units);
        Assert.Equal(2, dashboard.SalesCount);
        Assert.Equal(45m, dashboard.AverageTicket);
        Assert.Equal(new[] { ("Martelo", 6, 90m) }, dashboard.TopProductsByUnits.Select(p => (p.Product, p.Units, p.Value)));
        Assert.Equal(new[] { ("Martelo", 90m) }, dashboard.TopProductsByRevenue.Select(p => (p.Product, p.Value)));
    }

    [Fact]
    public void Variacao_compara_com_o_mes_anterior_inclusive_na_virada_do_ano()
    {
        var vendas = new[]
        {
            Venda(Martelo, new DateTime(2025, 12, 15), 4),
            Venda(Martelo, new DateTime(2026, 1, 10), 5),
        };

        var janeiro = DashboardRepository.Build(2026, 1, Hoje, vendas, Array.Empty<Product>(), Array.Empty<Shelf>());
        var dezembro = DashboardRepository.Build(2025, 12, Hoje, vendas, Array.Empty<Product>(), Array.Empty<Shelf>());

        Assert.Equal(25m, janeiro.RevenueChange);
        Assert.Null(dezembro.RevenueChange);
    }

    [Fact]
    public void Mes_sem_vendas_tem_ticket_zero_e_nao_falha()
    {
        var dashboard = DashboardRepository.Build(2026, 9, Hoje, Array.Empty<Sale>(), Array.Empty<Product>(), Array.Empty<Shelf>());

        Assert.Equal(0m, dashboard.Revenue);
        Assert.Equal(0m, dashboard.AverageTicket);
        Assert.Null(dashboard.RevenueChange);
        Assert.Null(dashboard.AverageOccupancy);
        Assert.Null(dashboard.GrossMargin);
        Assert.Equal(0, dashboard.SalesWithoutCost);
        Assert.Equal(30, dashboard.DailySales.Count);
    }

    [Fact]
    public void Margem_soma_so_as_vendas_com_custo_liquidas_de_devolucao_e_conta_as_sem_custo()
    {
        var vendas = new[]
        {
            Venda(Martelo, new DateTime(2026, 11, 2), 3, preco: 10m, custo: 4m),
            Venda(Martelo, new DateTime(2026, 11, 3), 5, devolvida: 2, preco: 20m, custo: 12.5m),
            Venda(Trena, new DateTime(2026, 11, 4), 2, preco: 15m),
            Venda(Luva, new DateTime(2026, 11, 5), 1, preco: 9m),
            Venda(Trena, new DateTime(2026, 11, 6), 4, devolvida: 4, preco: 15m),
            Venda(Martelo, new DateTime(2026, 11, 7), 2, devolvida: 2, preco: 10m, custo: 4m),
            Venda(Martelo, new DateTime(2026, 10, 30), 7, preco: 10m, custo: 1m),
        };

        var dashboard = DashboardRepository.Build(2026, 11, Hoje, vendas, Array.Empty<Product>(), Array.Empty<Shelf>());

        // (10 - 4) x 3 + (20 - 12,5) x (5 - 2); as sem custo e a de outubro ficam fora, e as
        // totalmente devolvidas não contam nem na margem nem entre as que ficaram de fora.
        Assert.Equal(40.5m, dashboard.GrossMargin);
        Assert.Equal(2, dashboard.SalesWithoutCost);
    }

    [Fact]
    public void Margem_negativa_aparece_e_mes_so_com_vendas_sem_custo_nao_tem_margem()
    {
        var abaixoDoCusto = new[] { Venda(Martelo, new DateTime(2026, 11, 2), 2, preco: 10m, custo: 12m) };
        var semCusto = new[] { Venda(Trena, new DateTime(2026, 11, 2), 2), Venda(Luva, new DateTime(2026, 11, 3), 1) };

        Assert.Equal(-4m, DashboardRepository.GrossMargin(abaixoDoCusto));
        Assert.Null(DashboardRepository.GrossMargin(semCusto));
        Assert.Equal(2, DashboardRepository.SalesWithoutCost(semCusto));
    }

    [Fact]
    public void Vendas_por_dia_trazem_todos_os_dias_do_mes_liquidos_de_devolucao()
    {
        var vendas = new[]
        {
            Venda(Martelo, new DateTime(2026, 2, 3, 9, 0, 0), 3),
            Venda(Martelo, new DateTime(2026, 2, 3, 18, 0, 0), 2, devolvida: 1),
            Venda(Trena, new DateTime(2026, 2, 28, 23, 59, 0), 1, preco: 30m),
        };

        var dias = DashboardRepository.DailySales(vendas, 2026, 2);

        Assert.Equal(28, dias.Count);
        Assert.Equal((3, 40m, 4), (dias[2].Day, dias[2].Revenue, dias[2].Units));
        Assert.Equal((28, 30m, 1), (dias[27].Day, dias[27].Revenue, dias[27].Units));
        Assert.Equal(0, dias[0].Units);
    }

    [Fact]
    public void Venda_totalmente_devolvida_conta_nas_devolvidas_do_mes_da_venda_e_fora_das_vendidas()
    {
        var vendas = new[]
        {
            Venda(Martelo, new DateTime(2026, 10, 5), 4, devolvida: 4),
            Venda(Martelo, new DateTime(2026, 10, 6), 3, devolvida: 1),
            Venda(Martelo, new DateTime(2026, 11, 1), 2),
            Venda(Martelo, new DateTime(2025, 10, 1), 9, devolvida: 9),
        };

        var meses = DashboardRepository.MonthlySales(vendas, 2026);

        Assert.Equal(new[] { (10, 2, 5, 20m), (11, 2, 0, 20m) },
            meses.Select(m => (m.Month, m.SoldUnits, m.ReturnedUnits, m.Revenue)));
    }

    [Fact]
    public void Mais_vendidos_em_unidades_ficam_nos_dez_primeiros_e_sem_os_zerados()
    {
        var produtos = Enumerable.Range(1, 12).Select(i => Produto(i, $"Produto {i:00}")).ToList();
        var vendas = produtos.Select(p => Venda(p, new DateTime(2026, 11, 5), p.ProId)).ToList();
        vendas.Add(Venda(Luva, new DateTime(2026, 11, 6), 50, devolvida: 50));

        var top = DashboardRepository.TopProductsByUnits(vendas, 10);

        Assert.Equal(10, top.Count);
        Assert.Equal("Produto 12", top[0].Product);
        Assert.DoesNotContain(top, p => p.Product == "Luva");
    }

    [Fact]
    public void Pizza_por_faturamento_separa_os_cinco_primeiros_e_soma_os_outros()
    {
        var produtos = Enumerable.Range(1, 7).Select(i => Produto(i, $"Produto {i}")).ToList();
        var vendas = produtos.Select(p => Venda(p, new DateTime(2026, 11, 5), p.ProId)).ToList();

        var dashboard = DashboardRepository.Build(2026, 11, Hoje, vendas, Array.Empty<Product>(), Array.Empty<Shelf>());

        Assert.Equal(new[] { "Produto 7", "Produto 6", "Produto 5", "Produto 4", "Produto 3" },
            dashboard.TopProductsByRevenue.Select(p => p.Product));
        Assert.Equal(30m, dashboard.OtherProductsRevenue);
    }

    [Fact]
    public void Cobertura_divide_o_saldo_total_pela_media_diaria_dos_ultimos_30_dias()
    {
        var vendas = new[]
        {
            // Dentro da janela: hoje e 29 dias antes.
            Venda(Martelo, new DateTime(2026, 11, 20, 18, 0, 0), 10),
            Venda(Martelo, new DateTime(2026, 10, 22), 6, devolvida: 1),
            // Fora: o 30º dia antes de hoje e amanhã.
            Venda(Martelo, new DateTime(2026, 10, 21, 23, 59, 0), 100),
            Venda(Martelo, new DateTime(2026, 11, 21), 100),
            Venda(Trena, new DateTime(2026, 11, 1), 3),
        };

        var cobertura = DashboardRepository.Coverage(new[] { Martelo, Trena, Luva }, vendas, Hoje, 10);

        // Trena: 4 / (3 / 30) = 40 dias; Martelo: (10 + 20) / (15 / 30) = 60 dias.
        Assert.Equal(new[] { ("Trena", 4, 40m), ("Martelo", 30, 60m) },
            cobertura.Select(c => (c.Product, c.Stock, c.Days)));
    }

    [Fact]
    public void Produto_sem_vendas_nos_30_dias_fica_fora_da_cobertura()
    {
        var vendas = new[]
        {
            Venda(Luva, new DateTime(2026, 9, 1), 5),
            Venda(Trena, new DateTime(2026, 11, 10), 2, devolvida: 2),
        };

        Assert.Empty(DashboardRepository.Coverage(new[] { Martelo, Trena, Luva }, vendas, Hoje, 10));
    }

    [Fact]
    public void Produto_que_vendeu_e_esta_sem_saldo_tem_cobertura_zero_e_o_minimo_de_referencia()
    {
        var esgotado = Produto(9, "Esgotado", minimo: 5);
        var vendas = new[] { Venda(esgotado, new DateTime(2026, 11, 19), 8) };

        var cobertura = Assert.Single(DashboardRepository.Coverage(new[] { esgotado }, vendas, Hoje, 10));

        Assert.Equal((0m, 0, 5), (cobertura.Days, cobertura.Stock, cobertura.MinimumStock));
    }

    [Fact]
    public void Produto_sem_custo_fica_fora_do_capital_parado_e_do_valor_do_estoque_e_e_contado_a_parte()
    {
        var semSaldo = Produto(4, "Sem saldo", custo: 100m);
        var semCustoESemSaldo = Produto(5, "Vazio");
        var produtos = new[] { Martelo, Trena, Luva, semSaldo, semCustoESemSaldo };

        var dashboard = DashboardRepository.Build(2026, 11, Hoje, Array.Empty<Sale>(), produtos, Array.Empty<Shelf>());

        // Martelo: (10 + 20) x 5; Trena: 4 x 8.
        Assert.Equal(new[] { ("Martelo", 30, 150m), ("Trena", 4, 32m) },
            dashboard.IdleCapital.Select(p => (p.Product, p.Units, p.Value)));
        Assert.Equal(182m, dashboard.StockValue);
        Assert.Equal(1, dashboard.ProductsWithoutCost);
    }

    [Fact]
    public void Abaixo_do_minimo_compara_o_saldo_total_e_ignora_minimo_zero()
    {
        var produtos = new[]
        {
            Produto(1, "Abaixo", deposito: 2, minimo: 5, prateleiras: 2),
            Produto(2, "No limite", deposito: 3, minimo: 5, prateleiras: 2),
            Produto(3, "Sem mínimo", deposito: 0, minimo: 0),
        };

        Assert.Equal(1, DashboardRepository.ProductsBelowMinimum(produtos));
    }

    [Fact]
    public void Prateleira_sem_volume_fica_fora_da_ocupacao()
    {
        var caixa = new Product { ProVolume = 2m };
        var semVolumeNoProduto = new Product { ProVolume = null };
        var prateleiras = new[]
        {
            new Shelf { SheName = "A1", SheVolume = 100m, Enters = new List<Enter> { new() { EntQntd = 18, Product = caixa }, new() { EntQntd = 5, Product = semVolumeNoProduto } } },
            new Shelf { SheName = "A2", SheVolume = 50m, Enters = new List<Enter>() },
            new Shelf { SheName = "B1", SheVolume = null, Enters = new List<Enter> { new() { EntQntd = 3, Product = caixa } } },
            new Shelf { SheName = "B2", SheVolume = 0m, Enters = new List<Enter>() },
        };

        var ocupacao = DashboardRepository.ShelfOccupancy(prateleiras);
        var dashboard = DashboardRepository.Build(2026, 11, Hoje, Array.Empty<Sale>(), Array.Empty<Product>(), prateleiras);

        // A1: 18 x 2 = 36 L sobre o teto útil de 90 L.
        Assert.Equal(new[] { ("A1", 40m), ("A2", 0m) }, ocupacao.Select(s => (s.Shelf, s.Occupancy)));
        Assert.Equal(20m, dashboard.AverageOccupancy);
    }
    [Fact]
    public void A_leitura_traz_o_ano_escolhido_o_mes_anterior_e_os_ultimos_30_dias()
    {
        var vendas = new[]
        {
            Venda(Martelo, new DateTime(2025, 12, 31, 23, 59, 0), 1), // mês anterior a janeiro
            Venda(Martelo, new DateTime(2025, 11, 30), 2),           // antes do mês anterior
            Venda(Martelo, new DateTime(2026, 1, 1), 3),             // ano escolhido
            Venda(Martelo, new DateTime(2026, 12, 31, 23, 59, 0), 4),
            Venda(Martelo, new DateTime(2027, 1, 1), 5),             // ano seguinte
        }.ToList();
        var hoje = new DateTime(2027, 3, 10, 9, 0, 0);
        vendas.Add(Venda(Martelo, new DateTime(2027, 2, 9), 6));        // 29 dias antes de hoje
        vendas.Add(Venda(Martelo, new DateTime(2027, 2, 8, 23, 59, 0), 7)); // 30 dias antes
        vendas.Add(Venda(Martelo, new DateTime(2027, 3, 10, 22, 0, 0), 8)); // hoje, depois da hora

        var lidas = DashboardRepository.SalesNeeded(vendas.AsQueryable(), 2026, 1, hoje).Select(s => s.SalQntd);

        Assert.Equal(new[] { 1, 3, 4, 6, 8 }, lidas);
    }
}
