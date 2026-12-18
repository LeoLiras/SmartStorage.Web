using System.Net;
using System.Net.Http;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using SmartStorage.Blazor.Authentication;
using SmartStorage.Blazor.Pages.Insights;
using SmartStorage.Blazor.Services;
using SmartStorage.Blazor.Services.IServices;
using SmartStorage.Blazor.Utils.API;
using SmartStorage.Blazor.Utils.Variables;
using Dialogo = SmartStorage.Blazor.Utils.ShowDialog.ShowDialog;

namespace SmartStorage.Blazor.Tests;

public class InsightsTests : BunitContext, IAsyncLifetime
{
    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    private IDialogService _dialogo = null!;

    private const string CaminhoDoDashboard = "api/storage/reports/v1/dashboard";

    private static object Dashboard(int ano, int mes, bool semVendas = false, decimal? margem = 412.3m, int semCusto = 1) => new
    {
        year = ano,
        month = mes,
        revenue = semVendas ? 0m : 1234.5m,
        revenueChange = semVendas ? (decimal?)null : 12.5m,
        units = semVendas ? 0 : 18,
        salesCount = semVendas ? 0 : 4,
        averageTicket = semVendas ? 0m : 308.63m,
        grossMargin = semVendas ? null : margem,
        salesWithoutCost = semVendas ? 0 : semCusto,
        stockValue = 8171.86m,
        productsWithoutCost = 2,
        productsBelowMinimum = 3,
        averageOccupancy = 25.4m,
        dailySales = Enumerable.Range(1, 30).Select(d => new { day = d, revenue = !semVendas && d == 5 ? 1234.5m : 0m, units = !semVendas && d == 5 ? 18 : 0 }),
        topProductsByUnits = semVendas ? Array.Empty<object>() : new object[] { new { product = "Capacete de Seguranca Branco", units = 18, value = 1234.5m } },
        topProductsByRevenue = semVendas ? Array.Empty<object>() : new object[] { new { product = "Capacete de Seguranca Branco", units = 18, value = 1234.5m } },
        otherProductsRevenue = 0m,
        monthlySales = semVendas ? Array.Empty<object>() : new object[] { new { month = mes, revenue = 1234.5m, soldUnits = 18, returnedUnits = 2 } },
        shelfOccupancy = new[] { new { shelf = "Prateleira A1", occupancy = 85.2m }, new { shelf = "Prateleira B1", occupancy = 15.3m } },
        coverage = new[] { new { product = "Trena de Aco 5 Metros", stock = 8, minimumStock = 5, days = 12.4m } },
        idleCapital = new[] { new { product = "Serra Circular 1400W", units = 3, value = 1500m } },
    };

    private ApiFalsa Monta(object dashboard = null)
    {
        var api = new ApiFalsa()
            .Responde(HttpMethod.Get, CaminhoDoDashboard, dashboard ?? Dashboard(DateTime.Today.Year, DateTime.Today.Month));

        _dialogo = Substitute.For<IDialogService>();
        var referencia = Substitute.For<IDialogReference>();
        referencia.Result.Returns(Task.FromResult<DialogResult?>(DialogResult.Ok(true)));
        _dialogo.ShowAsync<Pages.Dialog.Dialog>(default, default, default)
                .ReturnsForAnyArgs(Task.FromResult(referencia));

        var http = new HttpClient(api) { BaseAddress = new Uri("http://localhost/") };

        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton(new VariablesExtensions());
        Services.AddSingleton(new Dialogo(_dialogo, new SessionExpiration()));
        Services.AddSingleton<IReportsService>(new ReportsService(http));
        Services.AddSingleton<IAiService>(new AiService(http));
        AddAuthorization().SetAuthorized("admin");

        return api;
    }

    private IRenderedComponent<IComponent> RenderizaInsights()
    {
        var cut = Render(builder =>
        {
            builder.OpenComponent<MudPopoverProvider>(0);
            builder.CloseComponent();

            builder.OpenComponent<Insights>(1);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() => Assert.Contains("Olá, como posso ajudar?", cut.Markup));

        return cut;
    }

    private static AngleSharp.Dom.IElement Botao(IRenderedComponent<IComponent> cut, string texto)
        => cut.FindAll("button").First(b => b.TextContent.Trim() == texto);

    private List<string> TitulosDosDialogos()
        => _dialogo.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(IDialogService.ShowAsync))
            .Select(c => (string)c.GetArguments()[0]!)
            .ToList();

    private List<string> TextosDosDialogos()
        => _dialogo.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(IDialogService.ShowAsync))
            .Select(c => (string)((DialogParameters)c.GetArguments()[1]!)["ContentText"]!)
            .ToList();

    [Fact]
    public void Ao_abrir_pede_o_dashboard_do_mes_corrente_sem_baixar_as_vendas()
    {
        var api = Monta();
        var cut = RenderizaInsights();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".app-kpi")));
        var dashboard = api.Requisicoes.FindIndex(r => r.Caminho == CaminhoDoDashboard);
        Assert.Equal($"?month={DateTime.Today.Month}&year={DateTime.Today.Year}", api.Consultas[dashboard]);
        Assert.DoesNotContain(api.Requisicoes, r => r.Caminho.StartsWith("api/storage/sales"));
    }

    [Fact]
    public async Task Trocar_o_mes_e_o_ano_pede_o_dashboard_deles()
    {
        var anoAnterior = DateTime.Today.Year - 1;
        var api = Monta();
        var cut = RenderizaInsights();

        var seletores = cut.FindComponents<MudSelect<int>>();
        await cut.InvokeAsync(() => seletores.Single(s => s.Instance.Label == "Mês").Instance.ValueChanged.InvokeAsync(3));
        await cut.InvokeAsync(() => seletores.Single(s => s.Instance.Label == "Ano").Instance.ValueChanged.InvokeAsync(anoAnterior));

        Assert.Contains($"?month=3&year={DateTime.Today.Year}", api.Consultas);
        Assert.Equal($"?month=3&year={anoAnterior}", api.Consultas.Last());
    }

    [Fact]
    public void O_ano_oferece_o_corrente_e_os_quatro_anteriores()
    {
        Monta();
        var cut = RenderizaInsights();

        var ano = cut.FindComponents<MudSelect<int>>().Single(s => s.Instance.Label == "Ano");
        var anos = ano.FindComponents<MudSelectItem<int>>().Select(i => i.Instance.Value);

        Assert.Equal(Enumerable.Range(DateTime.Today.Year - 4, 5).Reverse(), anos);
    }

    [Fact]
    public void Cards_e_graficos_aparecem_com_os_numeros_do_dashboard()
    {
        Monta();
        var cut = RenderizaInsights();

        cut.WaitForAssertion(() => Assert.Equal(7, cut.FindAll(".app-kpi").Count));
        var cards = cut.FindAll(".app-kpi").Select(c => c.TextContent).ToList();
        Assert.Contains(cards, c => c.Contains("Faturamento") && c.Contains("R$ 1.234,50") && c.Contains("+12,5% sobre o mês anterior"));
        Assert.Contains(cards, c => c.Contains("Unidades vendidas") && c.Contains("18") && c.Contains("em 4 vendas"));
        Assert.Contains(cards, c => c.Contains("Margem bruta") && c.Contains("R$ 412,30") && c.Contains("1 venda sem custo fica fora"));
        Assert.Contains(cards, c => c.Contains("Valor do estoque") && c.Contains("R$ 8.171,86") && c.Contains("2 produtos com saldo sem custo"));
        Assert.Contains(cards, c => c.Contains("Abaixo do mínimo") && c.Contains("3"));
        Assert.Contains(cards, c => c.Contains("Ocupação média") && c.Contains("25,4%"));
        Assert.Equal(8, cut.FindAll(".app-insights-grid .mud-chart").Count);
        Assert.Contains("Taxa de devolução no ano: 10,0%", cut.Markup);
        Assert.Contains("(12 d)", cut.Markup);
    }

    [Fact]
    public void Cada_barra_leva_o_nome_completo_ao_tooltip_e_o_eixo_mostra_so_o_codigo_da_prateleira()
    {
        Monta();
        var cut = RenderizaInsights();
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".app-kpi")));

        var graficos = cut.FindComponents<MudChart>();
        var series = graficos.SelectMany(g => g.Instance.ChartSeries ?? new()).ToList();

        // Saldo 8 com mínimo 5: a parte até o mínimo e a que passa dele, com o nome inteiro.
        var trena = series.Where(s => s.Name == "Trena de Aco 5 Metros").ToList();
        Assert.Equal(new[] { 5d, 3d }, trena.Select(s => s.Data[0]));
        Assert.All(trena, s => Assert.Equal("{{SERIES_NAME}}", s.DataMarkerTooltipTitleFormat));
        Assert.Equal("saldo 8 · mínimo 5 · 12 dias", trena[0].DataMarkerTooltipSubtitleFormat);

        var ocupacao = graficos.Single(g => g.Instance.ChartSeries?.Any(s => s.Name == "Prateleira A1") == true);
        Assert.Equal(new[] { "A1", "B1" }, ocupacao.Instance.XAxisLabels);
        Assert.Equal(new[] { "#F87171", "#6D4AFF" }, ocupacao.Instance.ChartOptions.ChartPalette);
        Assert.Contains(series, s => s.Name == "Serra Circular 1400W" && s.DataMarkerTooltipSubtitleFormat == "R$ 1.500,00 · 3 un.");
    }

    [Fact]
    public void Mes_sem_vendas_mostra_os_cards_zerados_e_o_estoque()
    {
        Monta(Dashboard(DateTime.Today.Year, 9, semVendas: true));
        var cut = RenderizaInsights();

        cut.WaitForAssertion(() => Assert.Contains("Sem vendas no mês anterior", cut.Markup));
        Assert.Contains($"Sem vendas em 09/{DateTime.Today.Year}.", cut.Markup);
        Assert.Contains("R$ 8.171,86", cut.Markup);
        Assert.Equal("Margem bruta—Sem vendas no mês", Card(cut, "Margem bruta"));
        // Só os de estoque: ocupação, cobertura e capital parado.
        Assert.Equal(3, cut.FindAll(".app-insights-grid .mud-chart").Count);
    }

    [Theory]
    [InlineData(null, 3, "Margem bruta—3 vendas sem custo ficam fora", false)]
    [InlineData(250.75, 0, "Margem brutaR$ 250,75Todas as vendas do mês têm custo", false)]
    [InlineData(-18.5, 2, "Margem bruta-R$ 18,502 vendas sem custo ficam fora", true)]
    public void Margem_bruta_mostra_o_valor_e_as_vendas_sem_custo_que_ficaram_de_fora(double? margem, int semCusto, string texto, bool negativa)
    {
        Monta(Dashboard(DateTime.Today.Year, DateTime.Today.Month, margem: (decimal?)margem, semCusto: semCusto));
        var cut = RenderizaInsights();

        cut.WaitForAssertion(() => Assert.Equal(texto, Card(cut, "Margem bruta")));
        var valor = cut.FindAll(".app-kpi").First(c => c.TextContent.Contains("Margem bruta")).QuerySelector(".app-kpi-value")!;
        Assert.Equal(negativa, valor.ClassList.Contains("app-kpi-down"));
    }

    private static string Card(IRenderedComponent<IComponent> cut, string titulo)
        => string.Concat(cut.FindAll(".app-kpi").First(c => c.TextContent.Contains(titulo))
            .Children.Select(f => f.TextContent.Trim()));

    [Fact]
    public void Erro_do_dashboard_aparece_sem_travar_a_tela()
    {
        var api = Monta();
        api.Responde(HttpMethod.Get, CaminhoDoDashboard, "Mês inválido: informe de 1 a 12.", HttpStatusCode.BadRequest);
        var cut = RenderizaInsights();

        cut.WaitForAssertion(() => Assert.Equal(new[] { "Erro" }, TitulosDosDialogos()));
        Assert.Contains("Não foi possível carregar as estatísticas", cut.Markup);
        Assert.Empty(cut.FindAll(".app-busy"));
        Assert.All(cut.FindComponents<MudSelect<int>>(), s => Assert.False(s.Instance.Disabled));
        Assert.False(Botao(cut, "Excel").HasAttribute("disabled"));
        Assert.False(cut.FindComponent<MudIconButton>().Find("button").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("Excel", "api/storage/reports/v1/export-excel")]
    [InlineData("PDF", "api/storage/reports/v1/export-pdf")]
    public void Mes_sem_vendas_mostra_o_aviso_e_nao_trava_os_botoes(string botao, string caminho)
    {
        Monta().Responde(HttpMethod.Get, caminho, "Não há vendas em 10/2026.", HttpStatusCode.BadRequest);
        var cut = RenderizaInsights();

        Botao(cut, botao).Click();

        cut.WaitForAssertion(() => Assert.Equal(new[] { "Erro" }, TitulosDosDialogos()));
        Assert.Empty(cut.FindAll(".app-busy"));
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "downloadFile");
        Assert.False(Botao(cut, "Excel").HasAttribute("disabled"));
        Assert.False(Botao(cut, "PDF").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("Excel", "Vendas 11-{0}.xlsx")]
    [InlineData("PDF", "Vendas 11-{0}.pdf")]
    public async Task O_mes_e_o_ano_escolhidos_vao_na_requisicao_e_no_nome_do_arquivo(string botao, string arquivo)
    {
        var anoAnterior = DateTime.Today.Year - 1;
        var api = Monta()
            .Responde(HttpMethod.Get, "api/storage/reports/v1/export-excel", "planilha")
            .Responde(HttpMethod.Get, "api/storage/reports/v1/export-pdf", "pdf");
        var cut = RenderizaInsights();

        var seletores = cut.FindComponents<MudSelect<int>>();
        await cut.InvokeAsync(() => seletores.Single(s => s.Instance.Label == "Mês").Instance.ValueChanged.InvokeAsync(11));
        await cut.InvokeAsync(() => seletores.Single(s => s.Instance.Label == "Ano").Instance.ValueChanged.InvokeAsync(anoAnterior));

        Botao(cut, botao).Click();

        cut.WaitForAssertion(() => Assert.Contains(JSInterop.Invocations, i => i.Identifier == "downloadFile"));
        Assert.Contains($"?month=11&year={anoAnterior}", api.Consultas);
        var download = JSInterop.Invocations.Single(i => i.Identifier == "downloadFile");
        Assert.Equal(string.Format(arquivo, anoAnterior), download.Arguments[0]);
    }

    [Fact]
    public void Sem_escolha_o_relatorio_sai_do_mes_corrente()
    {
        var api = Monta().Responde(HttpMethod.Get, "api/storage/reports/v1/export-excel", "planilha");
        var cut = RenderizaInsights();

        Botao(cut, "Excel").Click();

        cut.WaitForAssertion(() => Assert.Contains(JSInterop.Invocations, i => i.Identifier == "downloadFile"));
        Assert.Contains($"?month={DateTime.Today.Month}&year={DateTime.Today.Year}", api.Consultas);
    }

    [Fact]
    public void Relatorio_gerado_e_baixado_sem_aviso()
    {
        Monta().Responde(HttpMethod.Get, "api/storage/reports/v1/export-excel", "planilha");
        var cut = RenderizaInsights();

        cut.FindAll("button").First(b => b.TextContent.Trim() == "Excel").Click();

        cut.WaitForAssertion(() => Assert.Contains(JSInterop.Invocations, i => i.Identifier == "downloadFile"));
        Assert.Empty(TitulosDosDialogos());
        Assert.Empty(cut.FindAll(".app-busy"));
    }

    [Theory]
    [InlineData("O serviço de IA está fora do ar.", HttpStatusCode.BadRequest)]
    [InlineData("O modelo de IA não foi baixado.", HttpStatusCode.BadRequest)]
    [InlineData("A chave do Gemini não está configurada ou é inválida.", HttpStatusCode.BadRequest)]
    [InlineData("Erro inesperado. Tente novamente.", HttpStatusCode.InternalServerError)]
    public void Erro_da_ia_vai_para_o_aviso_e_nao_para_o_chat(string mensagem, HttpStatusCode status)
    {
        Monta().Responde(HttpMethod.Post, "api/storage/ai/v1/analyse-sales", mensagem, status);
        var cut = RenderizaInsights();

        cut.FindComponent<MudTextField<string>>().Find("input").Change("Qual produto vendeu mais?");
        cut.FindComponent<MudIconButton>().Find("button").Click();

        cut.WaitForAssertion(() => Assert.Equal(new[] { "Erro" }, TitulosDosDialogos()));
        Assert.Contains(mensagem, TextosDosDialogos().Single());
        Assert.DoesNotContain(mensagem, cut.Markup);
        Assert.Empty(cut.FindAll(".app-busy"));
    }

    [Fact]
    public void Resposta_da_ia_aparece_no_chat()
    {
        Monta().Responde(HttpMethod.Post, "api/storage/ai/v1/analyse-sales", "O capacete foi o mais vendido.");
        var cut = RenderizaInsights();

        cut.FindComponent<MudTextField<string>>().Find("input").Change("Qual produto vendeu mais?");
        cut.FindComponent<MudIconButton>().Find("button").Click();

        cut.WaitForAssertion(() => Assert.Contains("O capacete foi o mais vendido.", cut.Markup));
        Assert.Empty(TitulosDosDialogos());
    }
}
