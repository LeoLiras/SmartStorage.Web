using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SmartStorage.AuthenticationAPI.Contract;
using SmartStorage.AuthenticationAPI.Services.Implementations;
using SmartStorage.MessageBus;
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.Enum;
using SmartStorage_Shared.Model;
using SmartStorage_Shared.VO;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// O cadastro com e-mail obrigatório dispara o link de confirmação, de 24 horas e uso único, e
/// os dois endpoints anônimos confirmam e reenviam sem revelar quais usuários existem (RF-38,
/// RN-35).
/// </summary>
public class ConfirmacaoDeEmailTests : IDisposable
{
    private const string LinkInvalido = "Link inválido ou vencido.";

    // Uma API por teste: os falsos guardam as chamadas e o estado de cada um.
    private readonly ApiEmMemoria _api = new();

    private User _criado;

    public ConfirmacaoDeEmailTests()
    {
        _api.Usuarios.FindByUsername(Arg.Any<string>()).Returns((User)null);
        _api.Usuarios.Create(Arg.Any<User>()).Returns(c =>
        {
            _criado = c.Arg<User>();
            _criado.Id = 10;
            return _criado;
        });
    }

    public void Dispose() => _api.Dispose();

    private HttpClient Administrador()
    {
        using var escopo = _api.Services.CreateScope();
        var token = escopo.ServiceProvider.GetRequiredService<ITokenGenerator>().GenerateAccessToken(
        [
            new Claim(JwtRegisteredClaimNames.UniqueName, "admin"),
            new Claim(ClaimTypes.Role, Role.Admin)
        ]);
        var cliente = _api.CreateClient();
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return cliente;
    }

    private static object Conta(string email) => new
    {
        username = "maria",
        fullname = "Maria Souza",
        password = "Senha@1234",
        email,
        type = (int)TipoUsuario.Usuario
    };

    private static async Task Recusa(HttpResponseMessage resposta, string mensagem)
    {
        Assert.Equal(mensagem, await resposta.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
    }

    private void NenhumEmailPublicado() =>
        _api.Fila.DidNotReceiveWithAnyArgs().SendMessage(default, default);

    private EmailConfirmationVO EmailPublicado()
    {
        var chamada = Assert.Single(_api.Fila.ReceivedCalls());
        Assert.Equal(EmailConfirmationVO.QueueName, chamada.GetArguments()[1]);
        return Assert.IsType<EmailConfirmationVO>(chamada.GetArguments()[0]);
    }

    #region Cadastro

    [Theory]
    [InlineData(null, "O e-mail é obrigatório.")]
    [InlineData("  ", "O e-mail é obrigatório.")]
    [InlineData("maria", "Informe um e-mail válido.")]
    public async Task Cadastro_sem_e_mail_valido_e_recusado_sem_gravar(string email, string mensagem)
    {
        using var cliente = Administrador();

        await Recusa(await cliente.PostAsJsonAsync("/api/auth/v1/create", Conta(email)), mensagem);

        _api.Usuarios.DidNotReceive().Create(Arg.Any<User>());
        NenhumEmailPublicado();
    }

    [Fact]
    public async Task Cadastro_grava_o_e_mail_pendente_e_publica_o_link_de_confirmacao()
    {
        UserToken emitido = null;
        _api.Tokens.CreateNewUserToken(Arg.Do<UserToken>(t => emitido = t));
        using var cliente = Administrador();

        var resposta = await cliente.PostAsJsonAsync("/api/auth/v1/create", Conta("  maria@example.com "));

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal(("maria@example.com", false, (DateTime?)null), (_criado.UseEmail, _criado.UseEmailConfirmed, _criado.UseEmailConfirmedAt));

        // O link de 24 horas, do dono certo, e o banco só com o hash do token que vai no e-mail.
        Assert.Equal((10L, TipoTokenUsuario.ConfirmacaoEmail), (emitido.UtkUseId, emitido.UtkType));
        Assert.Equal(TimeSpan.FromHours(24), emitido.UtkExpiresAt - emitido.UtkCreatedAt);

        var email = EmailPublicado();
        Assert.Equal(("Maria Souza", "maria@example.com"), (email.FullName, email.Email));

        var link = _api.Services.GetRequiredService<IFrontendLinks>().ConfirmEmail("TOKEN");
        Assert.StartsWith(link[..^"TOKEN".Length], email.Link);
        var token = Uri.UnescapeDataString(email.Link[(link.Length - "TOKEN".Length)..]);
        Assert.Equal(UserTokenServiceImplementation.Hash(token), emitido.UtkHash);
    }

    [Fact]
    public async Task E_mail_repetido_vira_recusa_de_regra()
    {
        _api.Usuarios.Create(Arg.Any<User>()).Throws(new DbUpdateException("Erro ao salvar.",
            new Exception("Cannot insert duplicate key row in object 'dbo.User' with unique index 'UQ_User_email'.")));
        using var cliente = Administrador();

        await Recusa(await cliente.PostAsJsonAsync("/api/auth/v1/create", Conta("maria@example.com")),
            "Já existe um usuário com esse e-mail.");
        NenhumEmailPublicado();
    }

    [Fact]
    public async Task Falha_ao_publicar_nao_desfaz_o_cadastro()
    {
        _api.Fila.When(f => f.SendMessage(Arg.Any<BaseMessage>(), Arg.Any<string>()))
            .Do(_ => throw new InvalidOperationException("RabbitMQ fora do ar"));
        using var cliente = Administrador();

        var resposta = await cliente.PostAsJsonAsync("/api/auth/v1/create", Conta("maria@example.com"));

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        _api.Usuarios.Received(1).Create(Arg.Any<User>());
    }

    #endregion

    #region Confirmação

    private User _dono;

    private void TokenGravado(string token, TipoTokenUsuario tipo = TipoTokenUsuario.ConfirmacaoEmail,
        DateTime? venceEm = null, DateTime? usadoEm = null)
    {
        _dono = new User { Id = 5, Username = "maria", UseEmail = "maria@example.com" };
        _api.Usuarios.FindUserTokenOwner(5).Returns(_dono);
        _api.Tokens.FindUserTokenByHash(UserTokenServiceImplementation.Hash(token)).Returns(new UserToken
        {
            UtkId = 1,
            UtkUseId = 5,
            UtkType = tipo,
            UtkExpiresAt = venceEm ?? DateTime.Now.AddHours(1),
            UtkUsedAt = usadoEm
        });
        _api.Tokens.MarkUserTokenUsed(1, Arg.Any<DateTime>()).Returns(true, false);
    }

    private async Task<HttpResponseMessage> Confirmar(object corpo)
    {
        // Sem Authorization: o link é aberto sem login.
        using var anonimo = _api.CreateClient();
        return await anonimo.PostAsJsonAsync("/api/auth/v1/confirm-email", corpo);
    }

    [Fact]
    public async Task Link_valido_confirma_o_e_mail_e_responde_204_sem_login()
    {
        TokenGravado("token-valido");

        var resposta = await Confirmar(new { token = "token-valido" });

        Assert.Equal(HttpStatusCode.NoContent, resposta.StatusCode);
        Assert.True(_dono.UseEmailConfirmed);
        Assert.NotNull(_dono.UseEmailConfirmedAt);
        _api.Usuarios.Received(1).Update(_dono);
    }

    [Fact]
    public async Task Link_e_de_uso_unico()
    {
        TokenGravado("token-valido");

        Assert.Equal(HttpStatusCode.NoContent, (await Confirmar(new { token = "token-valido" })).StatusCode);
        await Recusa(await Confirmar(new { token = "token-valido" }), LinkInvalido);
        _api.Usuarios.Received(1).Update(Arg.Any<User>());
    }

    public static TheoryData<string, TipoTokenUsuario, int, bool> LinksRecusados => new()
    {
        // token enviado, tipo gravado, minutos até vencer, já usado
        { "outro-token", TipoTokenUsuario.ConfirmacaoEmail, 60, false },
        { "token-gravado", TipoTokenUsuario.ConfirmacaoEmail, -1, false },
        { "token-gravado", TipoTokenUsuario.ConfirmacaoEmail, 60, true },
        { "token-gravado", TipoTokenUsuario.RedefinicaoSenha, 60, false },
        { "", TipoTokenUsuario.ConfirmacaoEmail, 60, false },
    };

    [Theory]
    [MemberData(nameof(LinksRecusados))]
    public async Task Link_inexistente_vencido_usado_ou_de_outro_tipo_tem_a_mesma_recusa(string enviado, TipoTokenUsuario tipo, int minutos, bool usado)
    {
        TokenGravado("token-gravado", tipo, DateTime.Now.AddMinutes(minutos), usado ? DateTime.Now.AddMinutes(-5) : null);

        await Recusa(await Confirmar(new { token = enviado }), LinkInvalido);

        Assert.False(_dono.UseEmailConfirmed);
        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
    }

    [Fact]
    public async Task Confirmacao_sem_corpo_tem_a_mesma_recusa()
    {
        await Recusa(await Confirmar(new { }), LinkInvalido);
    }

    #endregion

    #region Reenvio

    private async Task<HttpResponseMessage> Reenviar(object corpo)
    {
        using var anonimo = _api.CreateClient();
        return await anonimo.PostAsJsonAsync("/api/auth/v1/resend-confirmation", corpo);
    }

    private static User Pendente() => new()
    {
        Id = 7,
        Username = "pendente",
        FullName = "Usuário Pendente",
        UseEmail = "pendente@example.com",
        UseComId = 1
    };

    [Fact]
    public async Task Reenvio_para_e_mail_pendente_invalida_o_link_anterior_e_publica_outro()
    {
        _api.Usuarios.FindByUsername("pendente").Returns(Pendente());

        var resposta = await Reenviar(new { username = "pendente" });

        Assert.Equal(HttpStatusCode.NoContent, resposta.StatusCode);
        Received.InOrder(() =>
        {
            _api.Tokens.InvalidateUserTokens(7, TipoTokenUsuario.ConfirmacaoEmail, Arg.Any<DateTime>());
            _api.Tokens.CreateNewUserToken(Arg.Is<UserToken>(t => t.UtkUseId == 7 && t.UtkType == TipoTokenUsuario.ConfirmacaoEmail));
        });
        Assert.Equal("pendente@example.com", EmailPublicado().Email);
    }

    public static TheoryData<string, Action<User>> SemReenvio => new()
    {
        { "inexistente", _ => { } },
        { "pendente", u => u.UseEmail = null },
        { "pendente", u => u.UseEmailConfirmed = true },
        { "pendente", u => u.UseActive = false },
        { "pendente", u => u.UseComId = 2 },
    };

    [Theory]
    [MemberData(nameof(SemReenvio))]
    public async Task Reenvio_responde_204_exista_o_usuario_ou_nao_e_so_envia_ao_pendente(string username, Action<User> ajuste)
    {
        var usuario = Pendente();
        ajuste(usuario);
        _api.Usuarios.FindByUsername("pendente").Returns(usuario);
        _api.Usuarios.IsCompanyActive(2).Returns(false);

        var resposta = await Reenviar(new { username });

        Assert.Equal(HttpStatusCode.NoContent, resposta.StatusCode);
        Assert.Equal(0, resposta.Content.Headers.ContentLength ?? 0);
        _api.Tokens.DidNotReceiveWithAnyArgs().CreateNewUserToken(default);
        NenhumEmailPublicado();
    }

    [Fact]
    public async Task Reenvio_sem_username_responde_204()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Reenviar(new { })).StatusCode);
        NenhumEmailPublicado();
    }

    #endregion

    #region Lista de usuários

    [Fact]
    public async Task Lista_de_usuarios_traz_o_e_mail_e_a_situacao_sem_o_token()
    {
        _api.Usuarios.FindAll().Returns(
        [
            new User { Id = 1, Username = "admin", FullName = "Admin", UseEmail = "admin@example.com", UseEmailConfirmed = true, RefreshToken = "refresh-secreto" },
            new User { Id = 2, Username = "antigo", FullName = "Antigo" }
        ]);
        using var cliente = Administrador();

        var json = await cliente.GetStringAsync("/api/auth/v1");
        var lista = JsonDocument.Parse(json).RootElement;

        Assert.Equal(("admin@example.com", true), (lista[0].GetProperty("email").GetString(), lista[0].GetProperty("emailConfirmed").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, lista[1].GetProperty("email").ValueKind);
        Assert.False(lista[1].GetProperty("emailConfirmed").GetBoolean());
        Assert.Equal(
            ["active", "email", "emailConfirmed", "fullName", "id", "links", "pendingEmail", "type", "username"],
            lista[0].EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain("refresh-secreto", json);
    }

    #endregion
}
