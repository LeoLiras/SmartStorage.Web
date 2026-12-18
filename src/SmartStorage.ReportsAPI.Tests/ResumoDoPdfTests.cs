using System.Text;
using Microsoft.Extensions.Logging;
using QuestPDF.Infrastructure;
using SmartStorage.ReportsAPI.Repository;
using SmartStorage.ReportsAPI.Services.IServices;
using SmartStorage_Shared.Model;

namespace SmartStorage.ReportsAPI.Tests;

public class ResumoDoPdfTests
{
    private readonly LogFalso _log = new();

    private static Sale Venda(string produto, int quantidade, int devolvida = 0, decimal preco = 10m)
        => new()
        {
            SalDateSale = new DateTime(2026, 11, 5),
            SalQntd = quantidade,
            SalReturnedQntd = devolvida,
            SalPrice = preco,
            Enter = new Enter { Product = new Product { ProName = produto }, Shelf = new Shelf { SheName = "Prateleira A1" } },
        };

    private static readonly List<Sale> Vendas =
    [
        Venda("Martelo", 3),
        Venda("Martelo", 5, devolvida: 1, preco: 12.5m),
        Venda("Furadeira", 2, preco: 1234.5m),
    ];

    [Fact]
    public void Pergunta_leva_os_totais_do_mes_liquidos_de_devolucao()
    {
        var pergunta = ReportSummary.Question(Vendas, 2026, 11);

        Assert.Contains("vendas de 11/2026", pergunta);
        Assert.Contains("Vendas: 3\nUnidades vendidas: 9\nFaturamento: R$ 2.549,00\n", pergunta);
        Assert.Contains("Produto de maior faturamento: Furadeira\nProduto com mais unidades vendidas: Martelo\n", pergunta);
        Assert.EndsWith("- Furadeira: 2 unidades, R$ 2.469,00\n- Martelo: 7 unidades, R$ 80,00\n", pergunta);
    }

    [Fact]
    public void Depois_dos_30_maiores_o_resto_vai_somado()
    {
        var vendas = Enumerable.Range(1, 33).Select(n => Venda($"Produto {n}", 1, preco: n)).ToList();

        var pergunta = ReportSummary.Question(vendas, 2026, 11);

        Assert.Contains("- Produto 4: 1 unidades, R$ 4,00\n", pergunta);
        Assert.DoesNotContain("- Produto 3:", pergunta);
        Assert.EndsWith("- Outros (3 produtos): 3 unidades, R$ 6,00\n", pergunta);
    }

    [Fact]
    public async Task Resposta_da_ia_vira_o_resumo()
    {
        var ia = new IaFalsa(() => Task.FromResult("  Novembro foi puxado pela furadeira.\n"));

        var resumo = await ReportSummary.Generate(ia, _log, Vendas, 2026, 11);

        Assert.Equal("Novembro foi puxado pela furadeira.", resumo);
        Assert.Equal(ReportSummary.Question(Vendas, 2026, 11), ia.Pergunta);
        Assert.Empty(_log.Avisos);
    }

    // O HttpClient lança TaskCanceledException quando o prazo acaba.
    public static TheoryData<Exception> Falhas => new()
    {
        new HttpRequestException("A AIAPI respondeu 400: O serviço de IA está fora do ar."),
        new TaskCanceledException("prazo", new TimeoutException()),
    };

    [Theory]
    [MemberData(nameof(Falhas))]
    public async Task Falha_ou_prazo_esgotado_deixa_sem_resumo_e_vai_para_o_log(Exception falha)
    {
        var resumo = await ReportSummary.Generate(new IaFalsa(() => Task.FromException<string>(falha)), _log, Vendas, 2026, 11);

        Assert.Null(resumo);
        Assert.Same(falha, Assert.Single(_log.Avisos));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \n")]
    public async Task Resposta_vazia_deixa_sem_resumo(string resposta)
    {
        Assert.Null(await ReportSummary.Generate(new IaFalsa(() => Task.FromResult(resposta)), _log, Vendas, 2026, 11));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Novembro foi puxado pela furadeira.")]
    public void Pdf_sai_com_e_sem_o_resumo(string resumo)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        var pdf = ReportRepository.BuildPdf(Vendas, [new MonthTotal(11, 2549m)], resumo);

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }

    private sealed class IaFalsa(Func<Task<string>> resposta) : IAiService
    {
        public string Pergunta { get; private set; }

        public Task<string> AskAI(string question)
        {
            Pergunta = question;
            return resposta();
        }
    }

    private sealed class LogFalso : ILogger
    {
        public List<Exception> Avisos { get; } = new();

        public IDisposable BeginScope<TState>(TState state) => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
                Avisos.Add(exception);
        }
    }
}
