using Bunit;
using Microsoft.AspNetCore.Components;
using MudBlazor.Services;
using SmartStorage.Blazor.Pages.Product;

namespace SmartStorage.Blazor.Tests;

/// <summary>
/// Leitor da camera (#13). A leitura em si e do navegador, entao aqui fica o
/// contrato com o modulo JS: o que abre, o que avisa e o que desliga a camera.
/// </summary>
public class LeitorDeCodigoDeBarrasTests : BunitContext, IAsyncLifetime
{
    private readonly BunitJSModuleInterop _modulo;
    private readonly BunitJSModuleInterop _leitor;
    private readonly List<string> _lidos = new();

    public LeitorDeCodigoDeBarrasTests()
    {
        Services.AddMudServices();

        _modulo = JSInterop.SetupModule("./js/barcode-reader.js");
        _leitor = _modulo.SetupModule(chamada => chamada.Identifier == "createReader");
        _leitor.SetupVoid("stop").SetVoidResult();
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    private IRenderedComponent<BarcodeReader> Renderiza(string falha = null)
    {
        _leitor.Setup<string>("start").SetResult(falha);

        return Render<BarcodeReader>(parametros => parametros.Add(p => p.OnRead, _lidos.Add));
    }

    [Fact]
    public void Abre_a_camera_no_video_da_tela()
    {
        var cut = Renderiza();

        var criacao = Assert.Single(_modulo.Invocations["createReader"]);
        Assert.IsType<ElementReference>(criacao.Arguments[0]);
        Assert.Single(_leitor.Invocations["start"]);
        Assert.Single(cut.FindAll("video"));
    }

    [Fact]
    public async Task Codigo_lido_vai_para_quem_usa_o_leitor()
    {
        var cut = Renderiza();

        await cut.Instance.OnCodeRead("7891234567895");

        Assert.Equal(new[] { "7891234567895" }, _lidos);
    }

    [Theory]
    [InlineData("InsecureContext", "A câmera só funciona com o sistema aberto em HTTPS ou em localhost.")]
    [InlineData("NotAllowedError", "O navegador não liberou a câmera. Permita o acesso nas configurações do site.")]
    [InlineData("NotFoundError", "Nenhuma câmera encontrada neste dispositivo.")]
    [InlineData("NotReadableError", "Não foi possível ler pela câmera. Tente novamente.")]
    public void Camera_que_nao_abre_mostra_o_motivo(string falha, string mensagem)
    {
        var cut = Renderiza(falha);

        cut.WaitForAssertion(() => Assert.Contains(mensagem, cut.Markup));
        Assert.Empty(cut.FindAll("video"));
        Assert.Empty(_lidos);
    }

    [Fact]
    public async Task Falha_depois_de_aberta_mostra_o_aviso()
    {
        var cut = Renderiza();

        await cut.Instance.OnReaderFailed("TypeError");

        Assert.Contains("Não foi possível ler pela câmera. Tente novamente.", cut.Markup);
    }

    [Fact]
    public async Task Fechar_a_tela_desliga_a_camera_e_ignora_o_codigo_atrasado()
    {
        var leitor = Renderiza().Instance;

        await DisposeComponentsAsync();
        await leitor.OnCodeRead("7891234567895");

        Assert.Single(_leitor.Invocations["stop"]);
        Assert.Empty(_lidos);
    }

    [Fact]
    public async Task Fechar_durante_o_pedido_de_permissao_desliga_a_camera()
    {
        _leitor.Setup<string>("start");
        Render<BarcodeReader>(parametros => parametros.Add(p => p.OnRead, _lidos.Add));

        await DisposeComponentsAsync();

        Assert.Single(_leitor.Invocations["stop"]);
    }
}
