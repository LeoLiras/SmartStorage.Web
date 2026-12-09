using Microsoft.EntityFrameworkCore;
using SmartStorage.Shared.Auth;
using SmartStorage_API.Model.Context;
using SmartStorage_Shared.Model;

namespace SmartStorage.API.Tests;

/// <summary>
/// Toda consulta sai filtrada pela empresa do token (RF-36, D-36): as entidades raiz pelo próprio
/// ComId, e as que não o têm pela empresa do produto. Aqui só o SQL montado pelo EF, sem banco;
/// que uma empresa não veja a outra pelo gateway quem confere é o roteiro.
/// </summary>
public class FiltroPorEmpresaTests
{
    private sealed class EmpresaFixa(int? companyId) : ICompanyContext
    {
        public int? CompanyId { get; } = companyId;
    }

    private static SmartStorageContext Contexto(int? empresa)
        => new(new DbContextOptionsBuilder<SmartStorageContext>()
                .UseSqlServer("Server=localhost;Database=Nenhum;Trusted_Connection=True;TrustServerCertificate=True;")
                .Options,
            new EmpresaFixa(empresa));

    public static TheoryData<string, string> Consultas => new()
    {
        { nameof(SmartStorageContext.Users), "[UseComId]" },
        { nameof(SmartStorageContext.Products), "[ProComId]" },
        { nameof(SmartStorageContext.Shelves), "[SheComId]" },
        { nameof(SmartStorageContext.Employees), "[EmpComId]" },
        { nameof(SmartStorageContext.Invoices), "[InvComId]" },
        { nameof(SmartStorageContext.Enters), "[ProComId]" },
        { nameof(SmartStorageContext.Sales), "[ProComId]" },
        { nameof(SmartStorageContext.ProductStockMovements), "[ProComId]" },
        { nameof(SmartStorageContext.InvoiceItems), "[ProComId]" }
    };

    private static string Sql(SmartStorageContext contexto, string conjunto) => conjunto switch
    {
        nameof(SmartStorageContext.Users) => contexto.Users.ToQueryString(),
        nameof(SmartStorageContext.Products) => contexto.Products.ToQueryString(),
        nameof(SmartStorageContext.Shelves) => contexto.Shelves.ToQueryString(),
        nameof(SmartStorageContext.Employees) => contexto.Employees.ToQueryString(),
        nameof(SmartStorageContext.Invoices) => contexto.Invoices.ToQueryString(),
        nameof(SmartStorageContext.Enters) => contexto.Enters.ToQueryString(),
        nameof(SmartStorageContext.Sales) => contexto.Sales.ToQueryString(),
        nameof(SmartStorageContext.ProductStockMovements) => contexto.ProductStockMovements.ToQueryString(),
        nameof(SmartStorageContext.InvoiceItems) => contexto.InvoiceItems.ToQueryString(),
        _ => throw new ArgumentOutOfRangeException(nameof(conjunto))
    };

    [Theory]
    [MemberData(nameof(Consultas))]
    public void Consulta_filtra_pela_empresa_do_token(string conjunto, string coluna)
    {
        using var contexto = Contexto(7);

        var sql = Sql(contexto, conjunto);

        Assert.Contains("= 7;", sql);
        Assert.Contains("WHERE", sql);
        Assert.Contains(coluna, sql[sql.IndexOf("WHERE", StringComparison.Ordinal)..]);
    }

    [Theory]
    [MemberData(nameof(Consultas))]
    public void Sem_empresa_a_consulta_nao_traz_nada(string conjunto, string coluna)
    {
        _ = coluna;
        using var contexto = Contexto(null);

        Assert.Contains("WHERE 0 = 1", Sql(contexto, conjunto));
    }

    [Fact]
    public void Empresa_e_lida_a_cada_consulta_e_nao_fica_presa_no_modelo()
    {
        using var primeira = Contexto(3);
        using var segunda = Contexto(4);

        Assert.Contains("= 3;", primeira.Products.ToQueryString());
        Assert.Contains("= 4;", segunda.Products.ToQueryString());
    }

    [Fact]
    public void A_tabela_de_empresas_nao_e_filtrada()
    {
        using var contexto = Contexto(7);

        Assert.DoesNotContain("WHERE", contexto.Companies.ToQueryString());
    }

    // O link de e-mail é usado sem login: com o filtro, a busca pelo hash não acharia nada.
    [Fact]
    public void Os_links_de_email_nao_sao_filtrados()
    {
        using var contexto = Contexto(7);

        Assert.DoesNotContain("WHERE", contexto.UserTokens.ToQueryString());
    }
}
