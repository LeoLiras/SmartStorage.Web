using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SmartStorage.MessageBus;
using SmartStorage_Shared.VO;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// As mensagens que a AuthenticationAPI publica para a EmailAPI (RF-40): uma fila por tipo, e o
/// corpo com os campos do tipo de verdade.
/// </summary>
public class MensagensDeEmailTests : IClassFixture<ApiConfigurada>
{
    private readonly ApiConfigurada _api;

    public MensagensDeEmailTests(ApiConfigurada api) => _api = api;

    [Fact]
    public void Cada_tipo_de_mensagem_tem_a_sua_fila()
    {
        // O consumidor desserializa o corpo pelo tipo da fila: duas mensagens numa fila só
        // chegariam ao e-mail errado.
        var filas = new[]
        {
            EmailConfirmationVO.QueueName,
            PasswordResetVO.QueueName,
            PasswordChangedVO.QueueName,
            LowStockAlertVO.QueueName,
            NewProductAlertVO.QueueName,
        };

        Assert.Equal(filas.Length, filas.Distinct().Count());
    }

    public static TheoryData<BaseMessage, string[]> Mensagens => new()
    {
        { new EmailConfirmationVO { FullName = "Maria Souza", Email = "maria@example.com", Link = "https://app/user/confirm-email?token=abc" }, new[] { "FullName", "Email", "Link" } },
        { new PasswordResetVO { FullName = "Maria Souza", Email = "maria@example.com", Link = "https://app/user/reset-password?token=abc" }, new[] { "FullName", "Email", "Link" } },
        { new PasswordChangedVO { FullName = "Maria Souza", Email = "maria@example.com", ChangedAt = new DateTime(2026, 12, 9, 10, 0, 0) }, new[] { "FullName", "Email", "ChangedAt" } },
    };

    [Theory]
    [MemberData(nameof(Mensagens))]
    public void Corpo_publicado_leva_os_campos_do_tipo_da_mensagem(BaseMessage mensagem, string[] campos)
    {
        using var corpo = JsonDocument.Parse(RabbitMQMessageSender.Serialize(mensagem));

        foreach (var campo in campos)
            Assert.True(corpo.RootElement.TryGetProperty(campo, out _), $"faltou {campo}");

        var lida = (BaseMessage)JsonSerializer.Deserialize(RabbitMQMessageSender.Serialize(mensagem), mensagem.GetType())!;
        Assert.Equivalent(mensagem, lida);
    }

    [Fact]
    public void AuthenticationAPI_tem_o_publicador_da_fila()
    {
        using var escopo = _api.Services.CreateScope();

        var publicador = escopo.ServiceProvider.GetRequiredService<IRabbitMQMessageSender>();

        Assert.IsType<RabbitMQMessageSender>(publicador);
        Assert.Same(publicador, escopo.ServiceProvider.GetRequiredService<IRabbitMQMessageSender>());
    }
}
