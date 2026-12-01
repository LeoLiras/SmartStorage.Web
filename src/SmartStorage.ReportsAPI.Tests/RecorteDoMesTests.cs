using SmartStorage.ReportsAPI.Repository;
using SmartStorage_Shared.Model;

namespace SmartStorage.ReportsAPI.Tests;

public class RecorteDoMesTests
{
    private static Sale Venda(int id, DateTime data, int quantidade, int devolvida = 0, decimal preco = 10m, string produto = "Martelo")
        => new()
        {
            SalId = id,
            SalDateSale = data,
            SalQntd = quantidade,
            SalReturnedQntd = devolvida,
            SalPrice = preco,
            Enter = new Enter { Product = new Product { ProName = produto } },
        };

    private static readonly List<Sale> Vendas = new()
    {
        Venda(1, new DateTime(2026, 11, 1, 8, 0, 0), 3),
        Venda(2, new DateTime(2026, 11, 30, 23, 59, 0), 2, devolvida: 1),
        Venda(3, new DateTime(2026, 11, 15), 4, devolvida: 4),
        Venda(4, new DateTime(2026, 10, 31, 23, 59, 0), 5),
        Venda(5, new DateTime(2026, 12, 1), 6),
        Venda(6, new DateTime(2025, 11, 10), 7),
    };

    [Fact]
    public void O_mes_escolhido_traz_so_as_vendas_dele()
    {
        var ids = Vendas.AsQueryable().InMonth(2026, 11).Select(s => s.SalId).OrderBy(id => id);

        Assert.Equal(new[] { 1, 2 }, ids);
    }

    [Fact]
    public void O_mesmo_mes_de_outro_ano_fica_fora()
    {
        var ids = Vendas.AsQueryable().InMonth(2025, 11).Select(s => s.SalId);

        Assert.Equal(new[] { 6 }, ids);
    }

    [Fact]
    public void Venda_totalmente_devolvida_fica_fora_do_mes()
    {
        Assert.DoesNotContain(Vendas.AsQueryable().InMonth(2026, 11), s => s.SalId == 3);
    }

    [Fact]
    public void Mes_sem_vendas_volta_vazio()
    {
        Assert.Empty(Vendas.AsQueryable().InMonth(2026, 9));
    }

    [Fact]
    public void Mais_vendidos_somam_a_quantidade_liquida_de_devolucao()
    {
        var vendas = new[]
        {
            Venda(1, new DateTime(2026, 11, 2), 3, produto: "Martelo"),
            Venda(2, new DateTime(2026, 11, 3), 5, devolvida: 2, produto: "Martelo"),
            Venda(3, new DateTime(2026, 11, 4), 4, produto: "Trena"),
            Venda(4, new DateTime(2026, 11, 5), 2, produto: "Luva"),
        };

        var maisVendidos = ReportPeriod.MostSold(vendas, 2);

        Assert.Equal(new[] { new ProductQuantity("Martelo", 6), new ProductQuantity("Trena", 4) }, maisVendidos);
    }

    [Fact]
    public void Total_por_mes_do_ano_escolhido_e_liquido_de_devolucao_e_ignora_outros_anos()
    {
        var totais = Vendas.AsQueryable().MonthlyTotals(2026).ToList();

        // Novembro: 3 x 10 + (2 - 1) x 10 + (4 - 4) x 10; a de 2025 fica fora.
        Assert.Equal(new[]
        {
            new MonthTotal(10, 50m),
            new MonthTotal(11, 40m),
            new MonthTotal(12, 60m),
        }, totais);
    }
}
