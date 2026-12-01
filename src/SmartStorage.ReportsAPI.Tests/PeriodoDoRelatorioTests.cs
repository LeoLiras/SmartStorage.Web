using SmartStorage.ReportsAPI.Repository;
using SmartStorage.Shared.Validation;

namespace SmartStorage.ReportsAPI.Tests;

public class PeriodoDoRelatorioTests
{
    private static readonly DateTime Hoje = new(2026, 12, 1);

    [Fact]
    public void Sem_mes_e_ano_sai_o_mes_corrente()
    {
        Assert.Equal((2026, 12), ReportPeriod.Resolve(null, null, Hoje));
    }

    [Fact]
    public void Mes_e_ano_informados_valem_mesmo_no_passado_ou_no_futuro()
    {
        Assert.Equal((2026, 11), ReportPeriod.Resolve(11, 2026, Hoje));
        Assert.Equal((2025, 1), ReportPeriod.Resolve(1, 2025, Hoje));
        Assert.Equal((2027, 12), ReportPeriod.Resolve(12, 2027, Hoje));
    }

    [Theory]
    [InlineData(11, null)]
    [InlineData(null, 2025)]
    public void So_um_dos_dois_e_recusado(int? mes, int? ano)
    {
        var erro = Assert.Throws<BusinessException>(() => ReportPeriod.Resolve(mes, ano, Hoje));

        Assert.Equal("Período inválido: informe mês e ano.", erro.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    [InlineData(-1)]
    public void Mes_fora_de_1_a_12_e_recusado(int mes)
    {
        var erro = Assert.Throws<BusinessException>(() => ReportPeriod.Resolve(mes, 2026, Hoje));

        Assert.Equal("Mês inválido: informe de 1 a 12.", erro.Message);
    }

    [Fact]
    public void O_aviso_de_mes_sem_vendas_fala_do_mes_escolhido()
    {
        Assert.Equal("Não há vendas em 09/2026.", ReportPeriod.NoSalesMessage(2026, 9));
        Assert.Equal("Não há vendas em 12/2025.", ReportPeriod.NoSalesMessage(2025, 12));
    }
}
