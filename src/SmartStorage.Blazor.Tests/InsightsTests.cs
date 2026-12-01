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

    private ApiFalsa Monta()
    {
        var api = new ApiFalsa()
            .Responde(HttpMethod.Get, "api/storage/sales/v1", new[]
            {
                new
                {
                    id = 1,
                    idEnter = 3,
                    productId = 42,
                    productName = "Capacete de Seguranca Branco",
                    shelfName = "Prateleira B1",
                    salePrice = 10.0m,
                    qntd = 3,
                    returnedQntd = 0,
                    saleTotal = 30.0m,
                    dateSale = DateTime.Now.ToString("s"),
                },
            });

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
        Services.AddSingleton<ISaleService>(new SaleService(http));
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

    [Fact]
    public void Erro_da_ia_nao_aparece_como_resposta_no_chat()
    {
        Monta().Responde(HttpMethod.Post, "api/storage/ai/v1/analyse-sales", "Chave do Gemini ausente", HttpStatusCode.BadRequest);
        var cut = RenderizaInsights();

        cut.FindComponent<MudTextField<string>>().Find("input").Change("Qual produto vendeu mais?");
        cut.FindComponent<MudIconButton>().Find("button").Click();

        cut.WaitForAssertion(() => Assert.Equal(new[] { "Erro" }, TitulosDosDialogos()));
        Assert.DoesNotContain("Chave do Gemini ausente", cut.Markup);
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
