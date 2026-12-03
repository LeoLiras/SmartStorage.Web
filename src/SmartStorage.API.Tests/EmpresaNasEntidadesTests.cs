using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SmartStorage.Infraestructure.Context;
using SmartStorage_API.Migrations;
using SmartStorage_Shared.Model;

namespace SmartStorage.API.Tests;

public class EmpresaNasEntidadesTests
{
    public static TheoryData<Type, string> Colunas => new()
    {
        { typeof(User), nameof(User.UseComId) },
        { typeof(Product), nameof(Product.ProComId) },
        { typeof(Shelf), nameof(Shelf.SheComId) },
        { typeof(Employee), nameof(Employee.EmpComId) },
        { typeof(Invoice), nameof(Invoice.InvComId) }
    };

    private static IModel Modelo()
    {
        using var context = new SmartStorageContextFactory().CreateDbContext(Array.Empty<string>());

        return context.GetService<IDesignTimeModel>().Model;
    }

    [Theory]
    [MemberData(nameof(Colunas))]
    public void Entidade_raiz_pertence_a_uma_empresa_que_nao_pode_ser_excluida_com_ela(Type entidade, string coluna)
    {
        var propriedade = Modelo().FindEntityType(entidade).FindProperty(coluna);

        Assert.False(propriedade.IsNullable);
        Assert.Equal(Company.DefaultCompanyId, propriedade.GetDefaultValue());
        // Gerado na inclusão: o EF omite o 0 do INSERT, e o banco põe o padrão.
        Assert.Equal(ValueGenerated.OnAdd, propriedade.ValueGenerated);
        Assert.Equal(0, propriedade.Sentinel);

        var chave = Assert.Single(propriedade.GetContainingForeignKeys());
        Assert.Equal(typeof(Company), chave.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.Restrict, chave.DeleteBehavior);
    }

    [Theory]
    [MemberData(nameof(Colunas))]
    public void Seed_fica_todo_na_empresa_padrao(Type entidade, string coluna)
    {
        foreach (var linha in Modelo().FindEntityType(entidade).GetSeedData())
            Assert.Equal(Company.DefaultCompanyId, linha[coluna]);
    }

    [Fact]
    public void Codigo_do_produto_e_chave_da_nota_sao_unicos_por_empresa()
    {
        var modelo = Modelo();

        var codigo = Indice(modelo, typeof(Product), "UQ_Product_codigo");
        Assert.True(codigo.IsUnique);
        Assert.Equal([nameof(Product.ProComId), nameof(Product.ProCodigo)], codigo.Properties.Select(p => p.Name));
        Assert.Equal("[ProCodigo] IS NOT NULL", codigo.GetFilter());

        var chave = Indice(modelo, typeof(Invoice), "UQ_Invoice_chave");
        Assert.True(chave.IsUnique);
        Assert.Equal([nameof(Invoice.InvComId), nameof(Invoice.InvChave)], chave.Properties.Select(p => p.Name));
    }

    [Fact]
    public void Username_continua_unico_no_sistema_todo()
    {
        var username = Indice(Modelo(), typeof(User), "UQ_users_user_name");

        Assert.True(username.IsUnique);
        Assert.Equal(nameof(User.Username), Assert.Single(username.Properties).Name);
    }

    [Theory]
    [MemberData(nameof(Colunas))]
    public void Migration_preenche_a_coluna_anulavel_antes_de_torna_la_obrigatoria(Type entidade, string coluna)
    {
        _ = entidade;
        var operacoes = new AddCompanyToEntities().UpOperations.ToList();

        var adicao = operacoes.FindIndex(o => o is AddColumnOperation a && a.Name == coluna);
        var preenchimento = operacoes.FindIndex(o => o is SqlOperation s && s.Sql.Contains($"SET {coluna} = 1 WHERE {coluna} IS NULL"));
        var obrigatoria = operacoes.FindIndex(o => o is AlterColumnOperation a && a.Name == coluna);
        var chave = operacoes.FindIndex(o => o is AddForeignKeyOperation f && f.Columns.SequenceEqual([coluna]));

        Assert.True(((AddColumnOperation)operacoes[adicao]).IsNullable);
        Assert.True(adicao < preenchimento);
        Assert.True(preenchimento < obrigatoria);
        Assert.False(((AlterColumnOperation)operacoes[obrigatoria]).IsNullable);
        Assert.True(obrigatoria < chave);
        Assert.Equal(ReferentialAction.Restrict, ((AddForeignKeyOperation)operacoes[chave]).OnDelete);
    }

    private static IReadOnlyIndex Indice(IModel modelo, Type entidade, string nome)
        => modelo.FindEntityType(entidade).GetIndexes().Single(i => i.GetDatabaseName() == nome);
}
