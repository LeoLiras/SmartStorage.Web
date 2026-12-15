using System.Net;
using Microsoft.Extensions.Options;
using MimeKit;
using NSubstitute;
using SmartStorage.EmailAPI.Config;
using SmartStorage.EmailAPI.Repository;
using SmartStorage.EmailAPI.Repository.Interfaces;
using SmartStorage_Shared.VO;

namespace SmartStorage.EmailAPI.Tests;

/// <summary>
/// Os e-mails de conta vão para o endereço do usuário (RF-40), e os avisos de produto novo e de
/// estoque baixo, para os administradores que vêm na mensagem (RF-48).
/// </summary>
public class EnvioDeEmailTests
{
    private const string DoUsuario = "maria@example.com";

    private readonly ISmtpSender _sender = Substitute.For<ISmtpSender>();
    private readonly EmailRepository _repository;
    private MimeMessage _enviada;

    public EnvioDeEmailTests()
    {
        _sender.SendAsync(Arg.Do<MimeMessage>(m => _enviada = m)).Returns(Task.CompletedTask);

        var settings = new EmailSettings
        {
            Username = "smartstorage@example.com",
        };
        _repository = new EmailRepository(Options.Create(settings), _sender);
    }

    private string Destinatario() => Assert.Single(_enviada.To.Mailboxes).Address;

    [Fact]
    public async Task Confirmacao_vai_para_o_e_mail_da_mensagem_com_o_link_e_o_prazo()
    {
        const string link = "https://app/user/confirm-email?token=abc&x=1";

        await _repository.EmailConfirmationEmail(new EmailConfirmationVO { FullName = "Maria Souza", Email = DoUsuario, Link = link });

        Assert.Equal(DoUsuario, Destinatario());
        Assert.Contains(link, _enviada.TextBody);
        Assert.Contains("https://app/user/confirm-email?token=abc&amp;x=1", _enviada.HtmlBody);
        Assert.Contains("24 horas", _enviada.TextBody);
        Assert.Contains("24 horas", _enviada.HtmlBody);
    }

    [Fact]
    public async Task Redefinicao_vai_para_o_e_mail_da_mensagem_com_o_link_e_o_prazo()
    {
        const string link = "https://app/user/reset-password?token=abc";

        await _repository.PasswordResetEmail(new PasswordResetVO { FullName = "Maria Souza", Email = DoUsuario, Link = link });

        Assert.Equal(DoUsuario, Destinatario());
        Assert.Contains(link, _enviada.TextBody);
        Assert.Contains(link, _enviada.HtmlBody);
        Assert.Contains("30 minutos", _enviada.TextBody);
    }

    [Fact]
    public async Task Senha_alterada_vai_para_o_e_mail_da_mensagem_com_a_data()
    {
        await _repository.PasswordChangedEmail(new PasswordChangedVO
        {
            FullName = "Maria Souza",
            Email = DoUsuario,
            ChangedAt = new DateTime(2026, 12, 9, 14, 5, 0),
        });

        Assert.Equal(DoUsuario, Destinatario());
        Assert.Contains("09/12/2026 às 14:05", _enviada.TextBody);
        Assert.Contains("09/12/2026 às 14:05", WebUtility.HtmlDecode(_enviada.HtmlBody));
    }

    public static TheoryData<Func<EmailRepository, Task>> EmailsDeConta => new()
    {
        r => r.EmailConfirmationEmail(new EmailConfirmationVO { FullName = "<b>Maria</b>", Email = DoUsuario, Link = "https://app/x" }),
        r => r.PasswordResetEmail(new PasswordResetVO { FullName = "<b>Maria</b>", Email = DoUsuario, Link = "https://app/x" }),
        r => r.PasswordChangedEmail(new PasswordChangedVO { FullName = "<b>Maria</b>", Email = DoUsuario, ChangedAt = DateTime.Now }),
    };

    [Theory]
    [MemberData(nameof(EmailsDeConta))]
    public async Task E_mail_de_conta_sai_em_HTML_com_versao_em_texto_e_o_nome_codificado(Func<EmailRepository, Task> enviar)
    {
        await enviar(_repository);

        var corpo = Assert.IsType<MultipartAlternative>(_enviada.Body);
        Assert.Equal(2, corpo.Count);
        Assert.Contains("&lt;b&gt;Maria&lt;/b&gt;", _enviada.HtmlBody);
        Assert.DoesNotContain("<b>Maria</b>", _enviada.HtmlBody);
        Assert.Contains("<b>Maria</b>", _enviada.TextBody);
    }

    private static readonly string[] Administradores = ["ana@example.com", "bia@example.com"];

    private string[] Destinatarios() => _enviada.To.Mailboxes.Select(m => m.Address).ToArray();

    [Fact]
    public async Task Alerta_de_estoque_vai_num_e_mail_so_para_os_administradores_da_mensagem()
    {
        await _repository.LowStockEmail(new LowStockAlertVO { CompanyName = "Empresa", ProductName = "Caneta", Recipients = [.. Administradores] });

        Assert.Equal(Administradores, Destinatarios());
        await _sender.Received(1).SendAsync(Arg.Any<MimeMessage>());
        Assert.Contains("Caneta", _enviada.Subject);
    }

    [Fact]
    public async Task Produto_novo_vai_num_e_mail_so_para_os_administradores_da_mensagem()
    {
        await _repository.NewProductEmail(new NewProductAlertVO { Name = "Caneta", Descricao = "Caneta azul", Qntd = 12, Recipients = [.. Administradores] });

        Assert.Equal(Administradores, Destinatarios());
        await _sender.Received(1).SendAsync(Arg.Any<MimeMessage>());
        Assert.Contains("Produto: Caneta\nDescrição: Caneta azul\nQuantidade: 12", _enviada.TextBody.Replace("\r\n", "\n"));
    }
}
