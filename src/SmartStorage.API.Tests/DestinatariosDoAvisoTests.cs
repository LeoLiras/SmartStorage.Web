using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartStorage.MessageBus;
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.Enum;
using SmartStorage_API.Controllers;
using SmartStorage_API.Model.Context;
using SmartStorage_API.Service;
using SmartStorage_API.Service.Implementations;
using SmartStorage_Shared.Model;
using SmartStorage_Shared.VO;
using System.Text.Json;

namespace SmartStorage.API.Tests;

/// <summary>
/// Os avisos de produto novo e de estoque baixo vão para os administradores ativos da empresa com
/// e-mail confirmado (RF-48, D-40). A regra roda sobre uma lista, e a separação por empresa é
/// conferida no SQL montado pelo EF, sem banco.
/// </summary>
public class DestinatariosDoAvisoTests
{
    private static User Usuario(
        string email,
        TipoUsuario tipo = TipoUsuario.Administrador,
        bool ativo = true,
        bool confirmado = true,
        string pendente = null)
        => new() { UseEmail = email, UseType = tipo, UseActive = ativo, UseEmailConfirmed = confirmado, UsePendingEmail = pendente };

    private static List<string> Destinatarios(params User[] usuarios)
        => AlertRecipientBusinessImplementation.SelectRecipients(usuarios.AsQueryable()).ToList();

    [Fact]
    public void So_entram_administradores_ativos_com_e_mail_confirmado()
    {
        var destinatarios = Destinatarios(
            Usuario("bia@example.com"),
            Usuario("operador@example.com", tipo: TipoUsuario.Usuario),
            Usuario("geral@example.com", tipo: TipoUsuario.AdministradorGeral),
            Usuario("inativo@example.com", ativo: false),
            Usuario("pendente@example.com", confirmado: false),
            Usuario(null),
            Usuario(""),
            Usuario("ana@example.com"));

        Assert.Equal(["ana@example.com", "bia@example.com"], destinatarios);
    }

    [Fact]
    public void Na_troca_de_e_mail_o_aviso_vai_para_o_endereco_ja_confirmado()
    {
        var destinatarios = Destinatarios(Usuario("antigo@example.com", pendente: "novo@example.com"));

        Assert.Equal(["antigo@example.com"], destinatarios);
    }

    [Fact]
    public void Sem_administrador_que_receba_a_lista_sai_vazia()
        => Assert.Empty(Destinatarios(Usuario("operador@example.com", tipo: TipoUsuario.Usuario)));

    private sealed class EmpresaSete : ICompanyContext
    {
        public int? CompanyId => 7;
    }

    [Fact]
    public void A_busca_fica_na_empresa_do_token_e_so_le_o_e_mail()
    {
        using var contexto = new SmartStorageContext(
            new DbContextOptionsBuilder<SmartStorageContext>()
                .UseSqlServer("Server=localhost;Database=Nenhum;Trusted_Connection=True;TrustServerCertificate=True;")
                .Options,
            new EmpresaSete());

        var sql = AlertRecipientBusinessImplementation.SelectRecipients(contexto.Users).ToQueryString();

        Assert.Contains("= 7;", sql);
        Assert.Contains("[UseComId]", sql[sql.IndexOf("WHERE", StringComparison.Ordinal)..]);
        Assert.DoesNotContain("[UsePassword]", sql);
    }

    private sealed class DestinatariosFixos(params string[] emails) : IAlertRecipientBusiness
    {
        public List<string> FindAlertRecipients() => [.. emails];
    }

    private sealed class LogFalso<T> : ILogger<T>
    {
        public List<(LogLevel Nivel, string Texto)> Linhas { get; } = [];

        public IDisposable BeginScope<TState>(TState state) => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
            => Linhas.Add((logLevel, formatter(state, exception)));
    }

    private sealed class FilaFalsa : IRabbitMQMessageSender
    {
        public List<(BaseMessage Mensagem, string Fila)> Publicadas { get; } = [];

        public void SendMessage(BaseMessage baseMessage, string queueName) => Publicadas.Add((baseMessage, queueName));
    }

    private sealed class ProdutosFalsos : IProductBusiness
    {
        public ProductVO CreateNewProduct(ProductVO product) => product;

        public List<ProductVO> FindAllProducts() => throw new NotSupportedException();
        public (List<ProductVO> Items, int Total) FindProductsPage(int page, int pageSize, string search) => throw new NotSupportedException();
        public ProductVO FindProductByCode(string code) => throw new NotSupportedException();
        public ProductVO FindProductById(int id) => throw new NotSupportedException();
        public ProductVO UpdateProduct(int productId, ProductVO product) => throw new NotSupportedException();
        public ProductVO AdjustProductStock(int productId, int newQuantity, string reason) => throw new NotSupportedException();
    }

    [Fact]
    public void Produto_novo_leva_os_destinatarios_na_fila_e_nao_na_resposta()
    {
        var fila = new FilaFalsa();
        var controller = new ProductsController(new ProdutosFalsos(), new DestinatariosFixos("ana@example.com"), fila, new LogFalso<ProductsController>());

        var resposta = Assert.IsType<OkObjectResult>(controller.CreateNewProduct(
            new ProductVO { Name = "Parafuso", Descricao = "Parafuso sextavado", Qntd = 12, ProImage = [1, 2, 3] }));

        var (mensagem, nomeDaFila) = Assert.Single(fila.Publicadas);
        Assert.Equal(NewProductAlertVO.QueueName, nomeDaFila);
        Assert.Equal(["ana@example.com"], Assert.IsType<NewProductAlertVO>(mensagem).Recipients);
        Assert.DoesNotContain("ana@example.com", JsonSerializer.Serialize(resposta.Value));

        // O texto do e-mail usa estes três campos.
        var lido = JsonSerializer.Deserialize<NewProductAlertVO>(RabbitMQMessageSender.Serialize(mensagem));
        Assert.Equal(("Parafuso", "Parafuso sextavado", 12), (lido.Name, lido.Descricao, lido.Qntd));
    }

    [Fact]
    public void Produto_novo_sem_destinatario_e_cadastrado_sem_publicar_e_vai_para_o_log()
    {
        var fila = new FilaFalsa();
        var log = new LogFalso<ProductsController>();
        var controller = new ProductsController(new ProdutosFalsos(), new DestinatariosFixos(), fila, log);

        Assert.IsType<OkObjectResult>(controller.CreateNewProduct(
            new ProductVO { Id = 41, Name = "Parafuso", Descricao = "Parafuso sextavado", Qntd = 12 }));

        Assert.Empty(fila.Publicadas);
        var (nivel, texto) = Assert.Single(log.Linhas);
        Assert.Equal(LogLevel.Warning, nivel);
        Assert.Contains("não publicado para o produto 41", texto);
    }

    private static LowStockAlertVO Alerta(params string[] destinatarios)
        => StockAlertBusinessImplementation.BuildAlert(
            new Product { ProId = 41, ProName = "Produto 41", ProComId = 7, ProMinimumStock = 6, ProQntd = 2 },
            "Empresa Sete", totalQntd: 5, origin: "Venda", recipients: [.. destinatarios]);

    [Fact]
    public void Estoque_baixo_sem_destinatario_nao_publica_nem_lanca_e_vai_para_o_log()
    {
        var fila = new FilaFalsa();
        var log = new LogFalso<StockAlertBusinessImplementation>();

        // A venda já está gravada quando chega aqui: uma exceção a faria voltar erro.
        new StockAlertBusinessImplementation(null, null, null, fila, log).PublishAlert(Alerta());

        Assert.Empty(fila.Publicadas);
        var (nivel, texto) = Assert.Single(log.Linhas);
        Assert.Equal(LogLevel.Warning, nivel);
        Assert.Contains("não publicado para o produto 41: a empresa 7", texto);
    }

    [Fact]
    public void Estoque_baixo_com_destinatario_e_publicado_sem_o_e_mail_no_log()
    {
        var fila = new FilaFalsa();
        var log = new LogFalso<StockAlertBusinessImplementation>();

        new StockAlertBusinessImplementation(null, null, null, fila, log).PublishAlert(Alerta("ana@example.com"));

        var (mensagem, nomeDaFila) = Assert.Single(fila.Publicadas);
        Assert.Equal(LowStockAlertVO.QueueName, nomeDaFila);
        Assert.Equal(["ana@example.com"], Assert.IsType<LowStockAlertVO>(mensagem).Recipients);
        Assert.DoesNotContain("ana@example.com", Assert.Single(log.Linhas).Texto);
    }
}
