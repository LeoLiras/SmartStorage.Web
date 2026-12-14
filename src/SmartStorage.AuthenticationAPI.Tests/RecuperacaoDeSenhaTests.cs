using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SmartStorage.AuthenticationAPI.Contract;
using SmartStorage.AuthenticationAPI.Services.Implementations;
using SmartStorage.Configurations.Config;
using SmartStorage.MessageBus;
using SmartStorage.Shared.Enum;
using SmartStorage.Shared.Validation;
using SmartStorage.Shared.VO;
using SmartStorage_Shared.Model;
using SmartStorage_Shared.VO;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// "Esqueci minha senha": o link de 30 minutos só vai a quem tem e-mail confirmado, o pedido
/// responde igual exista o usuário ou não, e a senha nova segue a regra, encerra as sessões
/// abertas e é avisada por e-mail (RF-39, RF-46, RN-34, RN-35).
/// </summary>
public class RecuperacaoDeSenhaTests : IDisposable
{
    private const string LinkInvalido = "Link inválido ou vencido.";

    private const string SenhaAtual = "Atual@1234";

    // Uma API por teste: os falsos guardam as chamadas e o estado de cada um.
    private readonly ApiComSessao _api = new();

    private readonly IPasswordHasher _hasher;

    private readonly User _maria;

    public RecuperacaoDeSenhaTests()
    {
        using (var escopo = _api.Services.CreateScope())
            _hasher = escopo.ServiceProvider.GetRequiredService<IPasswordHasher>();

        _maria = new User
        {
            Id = 5,
            Username = "maria",
            FullName = "Maria Souza",
            Password = _hasher.Hash(SenhaAtual),
            UseType = TipoUsuario.Usuario,
            UseComId = 1,
            UseEmail = "maria@example.com",
            UseEmailConfirmed = true,
            UseSessionStamp = Guid.NewGuid()
        };

        _api.Usuarios.FindByUsername("maria").Returns(_maria);
        _api.Usuarios.FindByEmail("maria@example.com").Returns(_maria);
        _api.Usuarios.FindUserTokenOwner(5).Returns(_maria);
        _api.Usuarios.FindCompanyName(Arg.Any<int>()).Returns("Empresa Padrão");
        _api.Usuarios.Update(Arg.Any<User>()).Returns(c => c.Arg<User>());

        // A checagem da sessão de verdade, lendo o usuário em memória como leria o banco.
        _api.Sessoes.FindAsync("maria", Arg.Any<CancellationToken>())
            .Returns(_ => new UserSessionState(_maria.UseActive, _maria.UseSessionStamp, true));
    }

    public void Dispose() => _api.Dispose();

    private async Task<HttpResponseMessage> Anonimo(string rota, object corpo)
    {
        // Sem Authorization: o pedido e o link são usados sem login.
        using var anonimo = _api.CreateClient();
        return await anonimo.PostAsJsonAsync("/api/auth/v1/" + rota, corpo);
    }

    private static async Task Recusa(HttpResponseMessage resposta, string mensagem)
    {
        Assert.Equal(mensagem, await resposta.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
    }

    private void NenhumEmailPublicado() =>
        _api.Fila.DidNotReceiveWithAnyArgs().SendMessage(default, default);

    private T EmailPublicado<T>(string fila)
    {
        var chamada = Assert.Single(_api.Fila.ReceivedCalls());
        Assert.Equal(fila, chamada.GetArguments()[1]);
        return Assert.IsType<T>(chamada.GetArguments()[0]);
    }

    #region Pedido

    [Theory]
    [InlineData("maria")]
    [InlineData("  maria@example.com ")]
    public async Task Pedido_pelo_usuario_ou_pelo_e_mail_publica_o_link_de_30_minutos(string login)
    {
        _api.Usuarios.FindByUsername(login.Trim()).Returns(login.Trim() == "maria" ? _maria : null);
        UserToken emitido = null;
        _api.Tokens.CreateNewUserToken(Arg.Do<UserToken>(t => emitido = t));

        var resposta = await Anonimo("forgot-password", new { login });

        Assert.Equal(HttpStatusCode.NoContent, resposta.StatusCode);

        // O pedido novo invalida o anterior antes de gravar o link, que vale 30 minutos.
        Received.InOrder(() =>
        {
            _api.Tokens.InvalidateUserTokens(5, TipoTokenUsuario.RedefinicaoSenha, Arg.Any<DateTime>());
            _api.Tokens.CreateNewUserToken(Arg.Any<UserToken>());
        });
        Assert.Equal((5L, TipoTokenUsuario.RedefinicaoSenha), (emitido.UtkUseId, emitido.UtkType));
        Assert.Equal(TimeSpan.FromMinutes(30), emitido.UtkExpiresAt - emitido.UtkCreatedAt);

        var email = EmailPublicado<PasswordResetVO>(PasswordResetVO.QueueName);
        Assert.Equal(("Maria Souza", "maria@example.com"), (email.FullName, email.Email));

        // O banco só com o hash do token que vai no link.
        var link = _api.Services.GetRequiredService<IFrontendLinks>().ResetPassword("TOKEN");
        Assert.StartsWith(link[..^"TOKEN".Length], email.Link);
        var token = Uri.UnescapeDataString(email.Link[(link.Length - "TOKEN".Length)..]);
        Assert.Equal(UserTokenServiceImplementation.Hash(token), emitido.UtkHash);
    }

    public static TheoryData<string, Action<User>> SemLink => new()
    {
        { "ninguem", _ => { } },
        { "maria", u => u.UseEmail = null },
        { "maria", u => u.UseEmailConfirmed = false },
        { "maria", u => u.UseActive = false },
        { "maria", u => u.UseComId = 2 },
    };

    [Theory]
    [MemberData(nameof(SemLink))]
    public async Task Pedido_responde_igual_exista_o_usuario_ou_nao_e_so_envia_ao_e_mail_confirmado(string login, Action<User> ajuste)
    {
        var valido = await Anonimo("forgot-password", new { login = "maria" });
        _api.Fila.ClearReceivedCalls();
        _api.Tokens.ClearReceivedCalls();
        ajuste(_maria);
        _api.Usuarios.IsCompanyActive(2).Returns(false);

        var resposta = await Anonimo("forgot-password", new { login });

        Assert.Equal((valido.StatusCode, valido.Content.Headers.ContentLength ?? 0), (resposta.StatusCode, resposta.Content.Headers.ContentLength ?? 0));
        Assert.Equal(HttpStatusCode.NoContent, resposta.StatusCode);
        _api.Tokens.DidNotReceiveWithAnyArgs().CreateNewUserToken(default);
        NenhumEmailPublicado();
    }

    [Fact]
    public async Task Pedido_sem_login_responde_204()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Anonimo("forgot-password", new { })).StatusCode);
        NenhumEmailPublicado();
    }

    #endregion

    #region Redefinição

    private void LinkGravado(string token, TipoTokenUsuario tipo = TipoTokenUsuario.RedefinicaoSenha,
        DateTime? venceEm = null, DateTime? usadoEm = null)
    {
        _api.Tokens.FindUserTokenByHash(UserTokenServiceImplementation.Hash(token)).Returns(_ => new UserToken
        {
            UtkId = 1,
            UtkUseId = 5,
            UtkType = tipo,
            UtkExpiresAt = venceEm ?? DateTime.Now.AddMinutes(20),
            UtkUsedAt = usadoEm
        });
        _api.Tokens.MarkUserTokenUsed(1, Arg.Any<DateTime>()).Returns(true, false);
    }

    private Task<HttpResponseMessage> Redefinir(string token, string newPassword)
        => Anonimo("reset-password", new { token, newPassword });

    [Fact]
    public async Task Link_valido_troca_a_senha_derruba_a_sessao_aberta_e_avisa_por_e_mail()
    {
        // Uma sessão aberta com a senha antiga, aceita antes da troca.
        var login = await Anonimo("signin", new { userName = "maria", password = SenhaAtual });
        var sessao = await login.Content.ReadFromJsonAsync<TokenVO>();
        using var logado = _api.CreateClient();
        logado.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sessao!.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await logado.GetAsync("/api/auth/v1/my-account")).StatusCode);
        _api.Fila.ClearReceivedCalls();
        LinkGravado("token-valido");

        var resposta = await Redefinir("token-valido", "NovaSenha@1");

        Assert.Equal(HttpStatusCode.NoContent, resposta.StatusCode);
        Assert.True(_hasher.Verify("NovaSenha@1", _maria.Password));
        _api.Tokens.Received(1).MarkUserTokenUsed(1, Arg.Any<DateTime>());

        // O access token ainda no prazo cai na hora, e o refresh token antigo não renova.
        Assert.Equal(HttpStatusCode.Unauthorized, (await logado.GetAsync("/api/auth/v1/my-account")).StatusCode);
        var refresh = await Anonimo("refresh", new { sessao.AccessToken, sessao.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);

        var aviso = EmailPublicado<PasswordChangedVO>(PasswordChangedVO.QueueName);
        Assert.Equal(("Maria Souza", "maria@example.com"), (aviso.FullName, aviso.Email));
        Assert.Equal(HttpStatusCode.OK, (await Anonimo("signin", new { userName = "maria", password = "NovaSenha@1" })).StatusCode);
    }

    [Fact]
    public async Task Link_e_de_uso_unico()
    {
        LinkGravado("token-valido");

        Assert.Equal(HttpStatusCode.NoContent, (await Redefinir("token-valido", "NovaSenha@1")).StatusCode);
        await Recusa(await Redefinir("token-valido", "OutraSenha@2"), LinkInvalido);
        Assert.True(_hasher.Verify("NovaSenha@1", _maria.Password));
    }

    [Theory]
    [InlineData(SenhaAtual, "A nova senha precisa ser diferente da atual.")]
    [InlineData("fraca", PasswordPolicy.RuleMessage)]
    [InlineData(null, PasswordPolicy.RuleMessage)]
    public async Task Senha_recusada_responde_400_e_o_link_continua_valido(string senha, string mensagem)
    {
        LinkGravado("token-valido");
        var carimbo = _maria.UseSessionStamp;

        await Recusa(await Redefinir("token-valido", senha), mensagem);

        Assert.True(_hasher.Verify(SenhaAtual, _maria.Password));
        Assert.Equal(carimbo, _maria.UseSessionStamp);
        _api.Tokens.DidNotReceiveWithAnyArgs().MarkUserTokenUsed(default, default);
        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
        NenhumEmailPublicado();

        Assert.Equal(HttpStatusCode.NoContent, (await Redefinir("token-valido", "NovaSenha@1")).StatusCode);
    }

    public static TheoryData<string, TipoTokenUsuario, int, bool> LinksRecusados => new()
    {
        // token enviado, tipo gravado, minutos até vencer, já usado
        { "outro-token", TipoTokenUsuario.RedefinicaoSenha, 20, false },
        { "token-gravado", TipoTokenUsuario.RedefinicaoSenha, -1, false },
        { "token-gravado", TipoTokenUsuario.RedefinicaoSenha, 20, true },
        { "token-gravado", TipoTokenUsuario.ConfirmacaoEmail, 20, false },
        { "", TipoTokenUsuario.RedefinicaoSenha, 20, false },
    };

    [Theory]
    [MemberData(nameof(LinksRecusados))]
    public async Task Link_inexistente_vencido_usado_ou_de_outro_tipo_tem_a_mesma_recusa(string enviado, TipoTokenUsuario tipo, int minutos, bool usado)
    {
        LinkGravado("token-gravado", tipo, DateTime.Now.AddMinutes(minutos), usado ? DateTime.Now.AddMinutes(-5) : null);

        await Recusa(await Redefinir(enviado, "NovaSenha@1"), LinkInvalido);

        Assert.True(_hasher.Verify(SenhaAtual, _maria.Password));
        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Usuario_ou_empresa_desativados_depois_do_pedido_invalidam_o_link(bool usuarioAtivo, bool empresaAtiva)
    {
        LinkGravado("token-valido");
        _maria.UseActive = usuarioAtivo;
        _api.Usuarios.IsCompanyActive(1).Returns(empresaAtiva);

        await Recusa(await Redefinir("token-valido", "NovaSenha@1"), LinkInvalido);

        _api.Tokens.DidNotReceiveWithAnyArgs().MarkUserTokenUsed(default, default);
        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
    }

    [Fact]
    public async Task Redefinicao_sem_corpo_tem_a_recusa_do_link()
    {
        await Recusa(await Anonimo("reset-password", new { }), LinkInvalido);
    }

    [Fact]
    public async Task Falha_ao_publicar_o_aviso_nao_desfaz_a_troca()
    {
        LinkGravado("token-valido");
        _api.Fila.When(f => f.SendMessage(Arg.Any<BaseMessage>(), Arg.Any<string>()))
            .Do(_ => throw new InvalidOperationException("RabbitMQ fora do ar"));

        Assert.Equal(HttpStatusCode.NoContent, (await Redefinir("token-valido", "NovaSenha@1")).StatusCode);
        Assert.True(_hasher.Verify("NovaSenha@1", _maria.Password));
    }

    #endregion
}

/// <summary>
/// A <see cref="ApiEmMemoria"/> com a checagem da sessão ligada sobre um falso, para provar que
/// a sessão aberta recebe 401 depois da troca de senha.
/// </summary>
public class ApiComSessao : ApiEmMemoria
{
    public IUserSessionStore Sessoes { get; } = Substitute.For<IUserSessionStore>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureTestServices(services =>
        {
            services.AddScoped(_ => Sessoes);
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme,
                options => options.Events.OnTokenValidated = SessionValidation.ValidateAsync);
        });
    }
}
