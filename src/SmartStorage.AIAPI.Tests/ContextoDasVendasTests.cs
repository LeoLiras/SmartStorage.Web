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

    private static readonly DateTime Hoje = new(2026, 12, 18, 15, 30, 0);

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

    private static List<SaleLine> DoPeriodo(params Sale[] vendas) => vendas.AsQueryable().InTotalsPeriod(Hoje).ToList();

    private static string[] Separa(string csv) => csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void Total_por_produto_soma_o_liquido_do_maior_para_o_menor()
    {
        var linhas = Separa(SalesContext.ProductTotalsCsv(DoPeriodo(
            Venda(1, Hoje, quantidade: 3, preco: 10m, produto: "Martelo"),
            Venda(2, Hoje, quantidade: 5, devolvida: 1, preco: 12.5m, produto: "Martelo"),
            Venda(3, Hoje, quantidade: 1, preco: 999.9m, produto: "Furadeira"),
            Venda(4, Hoje, quantidade: 2, devolvida: 2, produto: "Devolvido"))));

        Assert.Equal(new[] { "Produto,Quantidade,Total", "Furadeira,1,999.90", "Martelo,7,80.00" }, linhas);
    }

    [Fact]
    public void Depois_dos_30_maiores_o_resto_vai_somado_em_outros()
    {
        var vendas = Enumerable.Range(1, 33).Select(n => Venda(n, Hoje, quantidade: 1, preco: n, produto: $"Produto {n}")).ToArray();

        var linhas = Separa(SalesContext.ProductTotalsCsv(DoPeriodo(vendas)));

        Assert.Equal(32, linhas.Length);
        Assert.Equal("Produto 33,1,33.00", linhas[1]);
        Assert.Equal("Produto 4,1,4.00", linhas[30]);
        Assert.Equal("Outros (3 produtos),3,6.00", linhas[31]);
    }

    [Fact]
    public void Com_30_produtos_nao_ha_linha_de_outros()
    {
        var vendas = Enumerable.Range(1, 30).Select(n => Venda(n, Hoje, produto: $"Produto {n}")).ToArray();

        Assert.DoesNotContain("Outros", SalesContext.ProductTotalsCsv(DoPeriodo(vendas)));
    }

    [Fact]
    public void Total_por_mes_soma_o_liquido_em_ordem_de_data()
    {
        var linhas = Separa(SalesContext.MonthTotalsCsv(DoPeriodo(
            Venda(1, new DateTime(2026, 12, 1), quantidade: 2, preco: 1.25m),
            Venda(2, new DateTime(2026, 2, 28, 23, 59, 59), quantidade: 4, devolvida: 1),
            Venda(3, new DateTime(2026, 2, 1), quantidade: 1, preco: 5m, produto: "Furadeira"))));

        Assert.Equal(new[] { "Mês,Quantidade,Total", "2026-02,4,35.00", "2026-12,2,2.50" }, linhas);
    }

    [Fact]
    public void Totais_vao_do_mes_corrente_ate_os_11_anteriores_inteiros()
    {
        var datas = DoPeriodo(
            Venda(1, new DateTime(2025, 12, 31, 23, 59, 59)),
            Venda(2, new DateTime(2026, 1, 1)),
            Venda(3, new DateTime(2026, 12, 31, 23, 59, 59)),
            Venda(4, new DateTime(2027, 1, 1))).Select(v => v.Date);

        Assert.Equal(new[] { new DateTime(2026, 1, 1), new DateTime(2026, 12, 31, 23, 59, 59) }, datas);
    }

    [Fact]
    public void Contexto_leva_os_dois_totais_e_as_vendas()
    {
        var vendas = new[] { Venda(1, Hoje) }.AsQueryable();

        var contexto = SalesContext.Build(vendas.MostRecent(), vendas.InTotalsPeriod(Hoje).ToList(), Hoje).ReplaceLineEndings("\n");

        Assert.Contains("Totais por produto, de 2026-01-01 a 2026-12-18:\nProduto,Quantidade,Total\nMartelo,2,20.00\n", contexto);
        Assert.Contains("só os meses com venda:\nMês,Quantidade,Total\n2026-12,2,20.00\n", contexto);
        Assert.Contains($"vendas mais recentes:\n{Cabecalho}\n2026-12-18,Martelo,Prateleira A1,2,20.00", contexto);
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

        var recentes = contexto.Sales.MostRecent().ToQueryString();
        var doPeriodo = contexto.Sales.InTotalsPeriod(Hoje).ToQueryString();

        Assert.Contains("TOP(", recentes);

        foreach (var sql in new[] { recentes, doPeriodo })
        {
            Assert.Contains("[ProComId]", sql);
            Assert.DoesNotContain("Employee", sql);
        }
    }

    private sealed class EmpresaFixa : ICompanyContext
    {
        public int? CompanyId => 7;
    }
}
