using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SmartStorage.Shared.Auth;
using SmartStorage_API.Migrations;
using SmartStorage_API.Model.Context;
using SmartStorage_Shared.Model;

namespace SmartStorage.API.Tests;

/// <summary>
/// O registro novo recebe a empresa do token na gravação (RN-32, D-36). Sem banco: o contexto só
/// rastreia as inclusões, e quem confere a coluna gravada pelo gateway é o roteiro.
/// </summary>
public class EmpresaNaGravacaoTests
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

    [Fact]
    public void Registro_novo_sem_empresa_recebe_a_do_token()
    {
        using var contexto = Contexto(7);
        var usuario = new User { Username = "novo" };
        var produto = new Product { ProName = "Produto" };
        var prateleira = new Shelf { SheName = "Prateleira" };
        var colaborador = new Employee { EmpName = "Colaborador" };
        var nota = new Invoice { InvChave = "nota" };
        contexto.AddRange(usuario, produto, prateleira, colaborador, nota);

        contexto.AssignCompanyToNewEntities();

        Assert.Equal(7, usuario.UseComId);
        Assert.Equal(7, produto.ProComId);
        Assert.Equal(7, prateleira.SheComId);
        Assert.Equal(7, colaborador.EmpComId);
        Assert.Equal(7, nota.InvComId);
    }

    [Fact]
    public void Empresa_posta_pelo_servidor_e_mantida()
    {
        using var contexto = Contexto(7);
        var produto = new Product { ProName = "Produto", ProComId = 3 };
        contexto.Add(produto);

        contexto.AssignCompanyToNewEntities();

        Assert.Equal(3, produto.ProComId);
    }

    [Fact]
    public void Registro_que_ja_existe_nao_muda_de_empresa()
    {
        using var contexto = Contexto(7);
        var produto = new Product { ProId = 10, ProName = "Produto", ProComId = 3 };
        contexto.Attach(produto);
        produto.ProName = "Produto alterado";

        contexto.AssignCompanyToNewEntities();

        Assert.Equal(3, produto.ProComId);
    }

    [Fact]
    public void Registro_novo_sem_empresa_na_requisicao_nao_e_gravado()
    {
        using var contexto = Contexto(null);
        contexto.Add(new Shelf { SheName = "Prateleira" });

        var erro = Assert.Throws<InvalidOperationException>(contexto.AssignCompanyToNewEntities);

        Assert.Contains("Shelf", erro.Message);
    }

    [Fact]
    public void Migration_so_tira_o_padrao_provisorio_da_empresa()
    {
        var colunas = new RemoveCompanyDefault().UpOperations
            .Select(o => Assert.IsType<AlterColumnOperation>(o))
            .ToList();

        Assert.Equal(["UseComId", "SheComId", "ProComId", "InvComId", "EmpComId"], colunas.Select(c => c.Name));
        Assert.All(colunas, c =>
        {
            Assert.Null(c.DefaultValue);
            Assert.False(c.IsNullable);
            Assert.Equal(1, c.OldColumn.DefaultValue);
        });
    }
}
