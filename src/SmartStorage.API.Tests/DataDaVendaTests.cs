using SmartStorage.Shared.Validation;

namespace SmartStorage.API.Tests;

public class DataDaVendaTests
{
    private static readonly DateTime MeioDoMes = new(2026, 12, 15);

    private static readonly DateTime PrimeiroDia = new(2026, 12, 1);

    private static readonly DateTime UltimoDia = new(2026, 12, 31);

    [Fact]
    public void Hoje_passa_em_qualquer_hora()
    {
        Assert.Null(SaleDatePolicy.Validate(MeioDoMes, MeioDoMes));
        Assert.Null(SaleDatePolicy.Validate(MeioDoMes.AddHours(23).AddMinutes(59), MeioDoMes));
    }

    [Fact]
    public void Ontem_dentro_do_mes_passa()
    {
        Assert.Null(SaleDatePolicy.Validate(MeioDoMes.AddDays(-1), MeioDoMes));
    }

    [Fact]
    public void Dia_primeiro_do_mes_passa()
    {
        Assert.Null(SaleDatePolicy.Validate(PrimeiroDia, MeioDoMes));
    }

    [Fact]
    public void Amanha_e_recusado_como_futuro()
    {
        Assert.Equal(SaleDatePolicy.FutureMessage, SaleDatePolicy.Validate(MeioDoMes.AddDays(1), MeioDoMes));
    }

    [Fact]
    public void Ultimo_dia_do_mes_anterior_e_recusado_depois_do_dia_primeiro()
    {
        Assert.Equal(SaleDatePolicy.PreviousMonthMessage, SaleDatePolicy.Validate(new DateTime(2026, 11, 30), MeioDoMes));
        Assert.Equal(SaleDatePolicy.PreviousMonthMessage, SaleDatePolicy.Validate(new DateTime(2026, 11, 30), new DateTime(2026, 12, 2)));
    }

    [Fact]
    public void No_dia_primeiro_o_dia_anterior_passa()
    {
        Assert.Null(SaleDatePolicy.Validate(new DateTime(2026, 11, 30, 18, 0, 0), PrimeiroDia));
        Assert.Null(SaleDatePolicy.Validate(PrimeiroDia, PrimeiroDia));
    }

    [Fact]
    public void No_dia_primeiro_dois_dias_antes_e_recusado()
    {
        Assert.Equal(SaleDatePolicy.PreviousMonthMessage, SaleDatePolicy.Validate(new DateTime(2026, 11, 29), PrimeiroDia));
    }

    [Fact]
    public void No_dia_primeiro_amanha_e_recusado()
    {
        Assert.Equal(SaleDatePolicy.FutureMessage, SaleDatePolicy.Validate(new DateTime(2026, 12, 2), PrimeiroDia));
    }

    [Fact]
    public void No_ultimo_dia_do_mes_o_mes_inteiro_passa_e_o_dia_seguinte_nao()
    {
        Assert.Null(SaleDatePolicy.Validate(PrimeiroDia, UltimoDia));
        Assert.Null(SaleDatePolicy.Validate(UltimoDia, UltimoDia));
        Assert.Equal(SaleDatePolicy.FutureMessage, SaleDatePolicy.Validate(new DateTime(2027, 1, 1), UltimoDia));
    }

    [Fact]
    public void Dia_primeiro_de_janeiro_aceita_o_ultimo_dia_do_ano_anterior()
    {
        var primeiroDeJaneiro = new DateTime(2027, 1, 1);

        Assert.Equal(new DateTime(2026, 12, 31), SaleDatePolicy.FirstAllowedDate(primeiroDeJaneiro));
        Assert.Null(SaleDatePolicy.Validate(new DateTime(2026, 12, 31), primeiroDeJaneiro));
        Assert.Equal(SaleDatePolicy.PreviousMonthMessage, SaleDatePolicy.Validate(new DateTime(2026, 12, 30), primeiroDeJaneiro));
    }

    [Fact]
    public void Data_vazia_e_recusada()
    {
        Assert.Equal(SaleDatePolicy.PreviousMonthMessage, SaleDatePolicy.Validate(default, MeioDoMes));
    }
}
