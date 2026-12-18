using Microsoft.EntityFrameworkCore;
using SmartStorage.AIAPI.Repository;
using SmartStorage.Shared.Auth;
using SmartStorage_API.Model.Context;
using SmartStorage_Shared.Model;

namespace SmartStorage.AIAPI.Tests;

public class ContextoDasVendasTests
{
    private const string Cabecalho = "Data,Produto,Prateleira,Quantidade,Total";

    private static readonly DateTime Inicio = new(2026, 1, 1, 9, 0, 0);

    private static Sale Venda(int id, DateTime data, int quantidade = 2, int devolvida = 0, decimal preco = 10m, string produto = "Martelo")
        => new()
        {
            SalId = id,
            SalEntId = 987654,
            SalDateSale = data,
            SalQntd = quantidade,
            SalReturnedQntd = devolvida,
            SalPrice = preco,
            SalCusto = 7.77m,
            Enter = new Enter
            {
                EntId = 987654,
                Product = new Product
                {
                    ProName = produto,
                    Employee = new Employee { EmpName = "Fulano de Tal", EmpCpf = "11122233344", EmpRg = "RG5556667" },
                },
                Shelf = new Shelf { SheName = "Prateleira A1" },
            },
        };

    private static string[] Linhas(params Sale[] vendas)
        => SalesContext.ToCsv(vendas.AsQueryable().MostRecent())
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void De_150_vendas_saem_as_100_mais_recentes()
    {
        // Da mais antiga para a mais nova, para a ordem vir da consulta e não da lista.
        var vendas = Enumerable.Range(1, 150).Select(n => Venda(n, Inicio.AddDays(n), produto: $"Produto {n}")).ToArray();

        var produtos = Linhas(vendas).Skip(1).Select(linha => linha.Split(',')[1]);

        Assert.Equal(Enumerable.Range(51, 100).Reverse().Select(n => $"Produto {n}"), produtos);
    }

    [Fact]
    public void Na_mesma_data_a_ultima_gravada_vem_primeiro()
    {
        var linhas = Linhas(Venda(1, Inicio, produto: "Primeira"), Venda(2, Inicio, produto: "Segunda"));

        Assert.Contains("Segunda", linhas[1]);
        Assert.Contains("Primeira", linhas[2]);
    }

    [Fact]
    public void Linha_traz_nomes_e_valores_liquidos_de_devolucao()
    {
        var linhas = Linhas(Venda(1, Inicio, quantidade: 5, devolvida: 2, preco: 1234.5m));

        Assert.Equal(new[] { Cabecalho, "2026-01-01,Martelo,Prateleira A1,3,3703.50" }, linhas);
    }

    [Fact]
    public void Venda_totalmente_devolvida_nao_ocupa_uma_das_100_vagas()
    {
        var vendas = Enumerable.Range(1, 100).Select(n => Venda(n, Inicio.AddDays(n)))
            .Append(Venda(101, Inicio.AddDays(101), quantidade: 4, devolvida: 4, produto: "Devolvido"))
            .ToArray();

        var linhas = Linhas(vendas);

        Assert.Equal(101, linhas.Length);
        Assert.DoesNotContain(linhas, linha => linha.Contains("Devolvido"));
    }

    [Fact]
    public void Nenhum_id_nem_dado_do_colaborador_vai_para_a_ia()
    {
        var csv = string.Join('\n', Linhas(Venda(123456, Inicio)));

        Assert.StartsWith(Cabecalho + "\n", csv);
        Assert.DoesNotContain("123456", csv);
        Assert.DoesNotContain("987654", csv);
        Assert.DoesNotContain("Fulano", csv);
        Assert.DoesNotContain("11122233344", csv);
        Assert.DoesNotContain("RG5556667", csv);
    }

    [Fact]
    public void Nome_com_virgula_ou_aspas_nao_quebra_as_colunas()
    {
        var linhas = Linhas(Venda(1, Inicio, produto: "Cano 1/2\", 3 m"));

        Assert.Equal("2026-01-01,\"Cano 1/2\"\", 3 m\",Prateleira A1,2,20.00", linhas[1]);
    }

    [Fact]
    public void Sem_vendas_sai_so_o_cabecalho()
    {
        Assert.Equal(new[] { Cabecalho }, Linhas());
    }

    // Só o SQL montado pelo EF, sem banco: a expressão que roda em memória aqui também precisa traduzir.
    [Fact]
    public void Consulta_traduz_para_sql_sem_ler_o_colaborador()
    {
        using var contexto = new SmartStorageContext(
            new DbContextOptionsBuilder<SmartStorageContext>()
                .UseSqlServer("Server=localhost;Database=Nenhum;Trusted_Connection=True;TrustServerCertificate=True;")
                .Options,
            new EmpresaFixa());

        var sql = contexto.Sales.MostRecent().ToQueryString();

        Assert.Contains("TOP(", sql);
        Assert.Contains("[ProComId]", sql);
        Assert.DoesNotContain("Employee", sql);
    }

    private sealed class EmpresaFixa : ICompanyContext
    {
        public int? CompanyId => 7;
    }
}
