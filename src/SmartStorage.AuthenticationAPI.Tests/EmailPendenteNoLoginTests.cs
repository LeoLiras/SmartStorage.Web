using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SmartStorage.AuthenticationAPI.Contract;
using SmartStorage.Shared.Enum;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// Quem tem e-mail cadastrado e não confirmado não entra, e quem não tem e-mail, de antes da #29,
/// continua entrando (RN-37). O aviso só sai com usuário e senha certos, como o da empresa inativa
/// (D-51), e a empresa inativa vale antes dele.
/// </summary>
public class EmailPendenteNoLoginTests : IClassFixture<ApiEmMemoria>
{
    private readonly ApiEmMemoria _api;

    private readonly User _usuario;

    public EmailPendenteNoLoginTests(ApiEmMemoria api)
    {
        _api = api;

        IPasswordHasher hasher;
        using (var escopo = _api.Services.CreateScope())
            hasher = escopo.ServiceProvider.GetRequiredService<IPasswordHasher>();

        _usuario = new User
        {
            Id = 12,
            Username = "pendente",
            FullName = "Usuário com E-mail Pendente",
            Password = hasher.Hash("pendente@123"),
            UseType = TipoUsuario.Usuario,
            UseComId = 12,
            UseEmail = "pendente@example.com",
            UseEmailConfirmed = false
        };

        _api.Usuarios.FindByUsername("pendente").Returns(_usuario);
        _api.Usuarios.FindCompanyName(12).Returns("Empresa Doze");
        _api.Usuarios.IsCompanyActive(12).Returns(true);
        _api.Usuarios.Update(Arg.Any<User>()).Returns(c => c.Arg<User>());
        _api.Usuarios.ClearReceivedCalls();
    }

    private async Task<(HttpStatusCode Status, string Corpo)> Entrar(string username, string senha)
    {
        using var cliente = _api.CreateClient();

        var resposta = await cliente.PostAsJsonAsync("/api/auth/v1/signin", new { userName = username, password = senha });

        return (resposta.StatusCode, await resposta.Content.ReadAsStringAsync());
    }

    private static string SemTraceId(string corpo)
    {
        var json = JsonNode.Parse(corpo)!.AsObject();
        json.Remove("traceId");
        return json.ToJsonString();
    }

    [Fact]
    public async Task Login_com_email_pendente_e_recusado_sem_emitir_token()
    {
        var resposta = await Entrar("pendente", "pendente@123");

        Assert.Equal((HttpStatusCode.BadRequest, "E-mail não confirmado."), resposta);
        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
    }

    [Fact]
    public async Task Usuario_sem_email_continua_entrando()
    {
        _usuario.UseEmail = null;

        Assert.Equal(HttpStatusCode.OK, (await Entrar("pendente", "pendente@123")).Status);
    }

    [Fact]
    public async Task Email_confirmado_entra()
    {
        _usuario.UseEmailConfirmed = true;

        Assert.Equal(HttpStatusCode.OK, (await Entrar("pendente", "pendente@123")).Status);
    }

    [Fact]
    public async Task Senha_errada_com_email_pendente_responde_igual_ao_usuario_inexistente()
    {
        var senhaErrada = await Entrar("pendente", "senha-errada");
        var inexistente = await Entrar("ninguem", "senha-errada");

        Assert.Equal(HttpStatusCode.Unauthorized, senhaErrada.Status);
        Assert.Equal(SemTraceId(inexistente.Corpo), SemTraceId(senhaErrada.Corpo));
    }

    [Fact]
    public async Task Empresa_inativa_vale_antes_do_email_pendente()
    {
        _api.Usuarios.IsCompanyActive(12).Returns(false);

        Assert.Equal((HttpStatusCode.BadRequest, "Empresa inativa."), await Entrar("pendente", "pendente@123"));
    }
}
