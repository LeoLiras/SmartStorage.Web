using System.Net;
using System.Net.Http.Json;
using NSubstitute;
using SmartStorage.MessageBus;
using SmartStorage.Shared.Enum;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// Os endpoints anônimos de e-mail e senha limitam as tentativas (RN-35, D-39): cinco por minuto
/// por IP, somando os quatro, e três e-mails por hora para o mesmo usuário. O limite por usuário
/// não muda a resposta, para não contar quem existe.
/// </summary>
public class LimiteDeTentativasTests : IDisposable
{
    private const string MuitasTentativas = "Muitas tentativas. Tente de novo em alguns minutos.";

    // Uma API por teste: a janela do limite vive na instância.
    private readonly ApiEmMemoria _api = new();

    private readonly User _maria = new()
    {
        Id = 5,
        Username = "maria",
        FullName = "Maria Souza",
        UseComId = 1,
        UseEmail = "maria@example.com"
    };

    public LimiteDeTentativasTests()
    {
        _api.Usuarios.FindByUsername("maria").Returns(_maria);
    }

    public void Dispose() => _api.Dispose();

    private async Task<HttpResponseMessage> Chamar(string rota, object corpo, string ip = "203.0.113.7")
    {
        using var anonimo = _api.CreateClient();
        using var pedido = new HttpRequestMessage(HttpMethod.Post, "/api/auth/v1/" + rota)
        {
            Content = JsonContent.Create(corpo)
        };
        // O que o gateway preenche com o IP de quem chamou.
        pedido.Headers.Add("X-Forwarded-For", ip);
        return await anonimo.SendAsync(pedido);
    }

    private void NenhumEmailPublicado() =>
        _api.Fila.DidNotReceiveWithAnyArgs().SendMessage(default, default);

    #region Por IP

    [Fact]
    public async Task Sexta_tentativa_no_minuto_pelo_mesmo_ip_responde_429_somando_os_quatro_endpoints()
    {
        var tentativas = new (string Rota, object Corpo)[]
        {
            ("forgot-password", new { login = "ninguem" }),
            ("resend-confirmation", new { username = "ninguem" }),
            ("confirm-email", new { token = "token-qualquer" }),
            ("reset-password", new { token = "token-qualquer", newPassword = "NovaSenha@1" }),
            ("forgot-password", new { login = "ninguem" }),
        };
        foreach (var (rota, corpo) in tentativas)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await Chamar(rota, corpo)).StatusCode);

        var sexta = await Chamar("resend-confirmation", new { username = "ninguem" });

        Assert.Equal(HttpStatusCode.TooManyRequests, sexta.StatusCode);
        Assert.Equal(MuitasTentativas, await sexta.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Outro_ip_tem_o_proprio_limite()
    {
        for (var i = 0; i < 5; i++)
            await Chamar("forgot-password", new { login = "ninguem" });

        Assert.Equal(HttpStatusCode.TooManyRequests, (await Chamar("forgot-password", new { login = "ninguem" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Chamar("forgot-password", new { login = "ninguem" }, "198.51.100.20")).StatusCode);
    }

    [Fact]
    public async Task Pedido_recusado_pelo_limite_nao_chega_ao_servico()
    {
        _maria.UseEmailConfirmed = true;
        for (var i = 0; i < 5; i++)
            await Chamar("forgot-password", new { login = "ninguem" });

        await Chamar("forgot-password", new { login = "maria" });

        _api.Tokens.DidNotReceiveWithAnyArgs().CreateNewUserToken(default);
        NenhumEmailPublicado();
    }

    [Fact]
    public async Task Login_nao_entra_no_limite_dos_endpoints_de_e_mail()
    {
        for (var i = 0; i < 6; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests,
                (await Chamar("signin", new { userName = "ninguem", password = "Senha@123" })).StatusCode);
    }

    #endregion

    #region Por usuário

    [Theory]
    [InlineData("forgot-password", true)]
    [InlineData("resend-confirmation", false)]
    public async Task Quarto_e_mail_na_hora_nao_sai_e_a_resposta_continua_204(string rota, bool emailConfirmado)
    {
        _maria.UseEmailConfirmed = emailConfirmado;
        object corpo = rota == "forgot-password" ? new { login = "maria" } : new { username = "maria" };

        _api.Tokens.CountUserTokensSince(5, Arg.Any<DateTime>()).Returns(2);
        Assert.Equal(HttpStatusCode.NoContent, (await Chamar(rota, corpo)).StatusCode);
        _api.Fila.ReceivedWithAnyArgs(1).SendMessage(default, default);

        _api.Fila.ClearReceivedCalls();
        _api.Tokens.ClearReceivedCalls();
        _api.Tokens.CountUserTokensSince(5, Arg.Any<DateTime>()).Returns(3);
        var quarto = await Chamar(rota, corpo);

        Assert.Equal(HttpStatusCode.NoContent, quarto.StatusCode);
        Assert.Equal(0, quarto.Content.Headers.ContentLength ?? 0);
        _api.Tokens.DidNotReceiveWithAnyArgs().CreateNewUserToken(default);
        NenhumEmailPublicado();
    }

    [Fact]
    public async Task Conta_os_links_da_ultima_hora()
    {
        _maria.UseEmailConfirmed = true;
        var antes = DateTime.Now;

        await Chamar("forgot-password", new { login = "maria" });

        _api.Tokens.Received(1).CountUserTokensSince(5,
            Arg.Is<DateTime>(d => d >= antes.AddHours(-1) && d <= DateTime.Now.AddHours(-1)));
    }

    #endregion
}
