using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SmartStorage.Infraestructure.Context;
using SmartStorage.Shared.Validation;
using SmartStorage_API.Migrations;
using SmartStorage_Shared.Model;

namespace SmartStorage.API.Tests;

public class EmpresaPadraoTests
{
    [Theory]
    [InlineData("11222333000181")]
    // Exemplo da Receita para o CNPJ alfanumérico: 12.ABC.345/01DE-35.
    [InlineData("12ABC34501DE35")]
    public void Cnpj_com_os_digitos_verificadores_certos_e_valido(string cnpj)
    {
        Assert.True(CnpjPolicy.IsValid(cnpj));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("11222333000182")]
    [InlineData("11222333000191")]
    [InlineData("12ABC34501DE36")]
    [InlineData("11.222.333/0001-81")]
    [InlineData("1122233300018")]
    [InlineData("112223330001811")]
    [InlineData("12abc34501de35")]
    [InlineData("12ABC34501DEA5")]
    [InlineData("00000000000000")]
    [InlineData("11111111111111")]
    public void Cnpj_fora_do_formato_ou_com_digito_errado_e_recusado(string cnpj)
    {
        Assert.False(CnpjPolicy.IsValid(cnpj));
    }

    [Fact]
    public void Empresa_padrao_nasce_ativa_e_com_cnpj_valido()
    {
        using var context = new SmartStorageContextFactory().CreateDbContext(Array.Empty<string>());

        var modelo = context.GetService<IDesignTimeModel>().Model;
        var empresa = Assert.Single(modelo.FindEntityType(typeof(Company)).GetSeedData());

        Assert.Equal(1, empresa[nameof(Company.ComId)]);
        Assert.True((bool)empresa[nameof(Company.ComActive)]);
        Assert.True(CnpjPolicy.IsValid((string)empresa[nameof(Company.ComCnpj)]));
    }

    [Fact]
    public void Cnpj_e_unico_entre_as_empresas()
    {
        using var context = new SmartStorageContextFactory().CreateDbContext(Array.Empty<string>());

        var indice = context.Model.FindEntityType(typeof(Company)).GetIndexes()
            .Single(i => i.GetDatabaseName() == "UQ_Company_cnpj");

        Assert.True(indice.IsUnique);
        Assert.Equal(nameof(Company.ComCnpj), Assert.Single(indice.Properties).Name);
    }

    [Fact]
    public void Migration_so_cria_a_tabela_de_empresas()
    {
        var tabelas = new AddCompany().UpOperations
            .Select(o => o switch
            {
                CreateTableOperation t => t.Name,
                InsertDataOperation d => d.Table,
                CreateIndexOperation i => i.Table,
                _ => o.GetType().Name
            })
            .Distinct();

        Assert.Equal("Company", Assert.Single(tabelas));
    }
}
