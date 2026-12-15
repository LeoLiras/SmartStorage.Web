using SmartStorage_API.Service.Implementations;
using SmartStorage_Shared.Model;
using SmartStorage_Shared.VO;
using System.Text.Json;

namespace SmartStorage.API.Tests;

/// <summary>
/// O alerta de estoque mínimo leva a empresa do produto (RF-36, D-37): a EmailAPI consome a fila sem
/// token e não teria como descobri-la. Quando o alerta sai, quem confere é o roteiro (CT-34).
/// </summary>
public class AlertaDeEstoqueTests
{
    private static LowStockAlertVO Alerta()
        => StockAlertBusinessImplementation.BuildAlert(
            new Product { ProId = 41, ProName = "Produto 41", ProComId = 7, ProMinimumStock = 6, ProQntd = 2 },
            "Empresa Sete",
            totalQntd: 5,
            origin: "Venda",
            recipients: ["ana@example.com", "bia@example.com"]);

    [Fact]
    public void Leva_a_empresa_do_produto()
    {
        var alerta = Alerta();

        Assert.Equal(7, alerta.CompanyId);
        Assert.Equal("Empresa Sete", alerta.CompanyName);
    }

    [Fact]
    public void Leva_o_produto_e_os_saldos()
    {
        var alerta = Alerta();

        Assert.Equal(41, alerta.ProductId);
        Assert.Equal("Produto 41", alerta.ProductName);
        Assert.Equal(6, alerta.MinimumStock);
        Assert.Equal(5, alerta.TotalQntd);
        Assert.Equal(2, alerta.WarehouseQntd);
        Assert.Equal(3, alerta.ShelvesQntd);
        Assert.Equal("Venda", alerta.Origin);
    }

    [Fact]
    public void A_empresa_chega_a_quem_consome_a_fila()
    {
        var recebido = JsonSerializer.Deserialize<LowStockAlertVO>(JsonSerializer.Serialize(Alerta()));

        Assert.Equal(7, recebido.CompanyId);
        Assert.Equal("Empresa Sete", recebido.CompanyName);
    }

    [Fact]
    public void Os_destinatarios_chegam_a_quem_consome_a_fila()
    {
        var recebido = JsonSerializer.Deserialize<LowStockAlertVO>(JsonSerializer.Serialize(Alerta()));

        Assert.Equal(["ana@example.com", "bia@example.com"], recebido.Recipients);
    }
}
