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
using SmartStorage.Shared.Auth;
using SmartStorage.Shared.Enum;
using SmartStorage_Shared.Model;
using SmartStorage_Shared.VO;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// Trocar o e-mail exige confirmar o endereço novo, e até lá o antigo continua valendo (RF-38):
/// pela edição do administrador e pela própria conta, o novo espera em UsePendingEmail, recebe o
/// link e só substitui o atual na confirmação.
/// </summary>
public class TrocaDeEmailTests : IDisposable
{
    private const string Repetido = "Já existe um usuário com esse e-mail.";

    // Uma API por teste: os falsos guardam as chamadas e o estado de cada um.
    private readonly ApiEmMemoria _api = new();

    private readonly IPasswordHasher _hasher;

    private readonly User _maria;

    public TrocaDeEmailTests()
    {
        using (var escopo = _api.Services.CreateScope())
            _hasher = escopo.ServiceProvider.GetRequiredService<IPasswordHasher>();

        _maria = new User
        {
            Id = 3,
            Username = "maria",
            FullName = "Maria Souza",
            Password = _hasher.Hash("Maria@1234"),
            UseType = TipoUsuario.Usuario,
            UseComId = 1,
            UseEmail = "maria@example.com",
            UseEmailConfirmed = true,
            UseEmailConfirmedAt = new DateTime(2026, 12, 1)
        };

        _api.Usuarios.FindById(3).Returns(_maria);
        _api.Usuarios.FindByUsername("maria").Returns(_maria);
        _api.Usuarios.FindUserTokenOwner(3).Returns(_maria);
        _api.Usuarios.FindCompanyName(Arg.Any<int>()).Returns("Empresa Padrão");
        _api.Usuarios.Update(Arg.Any<User>()).Returns(c => c.Arg<User>());
    }

    public void Dispose() => _api.Dispose();

    private HttpClient Cliente(string username, string papel)
    {
        using var escopo = _api.Services.CreateScope();
        var token = escopo.ServiceProvider.GetRequiredService<ITokenGenerator>().GenerateAccessToken(
        [
            new Claim(JwtRegisteredClaimNames.UniqueName, username),
            new Claim(ClaimTypes.Role, papel)
        ]);
        var cliente = _api.CreateClient();
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return cliente;
    }

    private async Task<HttpResponseMessage> EditarPeloAdministrador(string email)
    {
        using var cliente = Cliente("admin", Role.Admin);
        return await cliente.PostAsJsonAsync("/api/auth/v1/update-credentials/3",
            new { fullName = "Maria Souza", type = (int)TipoUsuario.Usuario, email });
    }

    private async Task<HttpResponseMessage> EditarAPropriaConta(string email)
    {
        using var cliente = Cliente("maria", Role.Client);
        return await cliente.PutAsJsonAsync("/api/auth/v1/my-account",
            new { fullName = "Maria Souza", currentPassword = "Maria@1234", email });
    }

    private static async Task Recusa(HttpResponseMessage resposta, string mensagem)
    {
        Assert.Equal(mensagem, await resposta.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
    }

    private void NenhumEmailPublicado() =>
        _api.Fila.DidNotReceiveWithAnyArgs().SendMessage(default, default);

    private EmailConfirmationVO LinkPublicado()
    {
        var chamada = Assert.Single(_api.Fila.ReceivedCalls());
        Assert.Equal(EmailConfirmationVO.QueueName, chamada.GetArguments()[1]);
        return Assert.IsType<EmailConfirmationVO>(chamada.GetArguments()[0]);
    }

    private void LinkGravado(string token)
    {
        _api.Tokens.FindUserTokenByHash(UserTokenServiceImplementation.Hash(token)).Returns(_ => new UserToken
        {
            UtkId = 1,
            UtkUseId = 3,
            UtkType = TipoTokenUsuario.ConfirmacaoEmail,
            UtkExpiresAt = DateTime.Now.AddHours(1)
        });
        _api.Tokens.MarkUserTokenUsed(1, Arg.Any<DateTime>()).Returns(true, false);
    }

    private async Task<HttpResponseMessage> Confirmar(string token)
    {
        using var anonimo = _api.CreateClient();
        return await anonimo.PostAsJsonAsync("/api/auth/v1/confirm-email", new { token });
    }

    public static TheoryData<string> Caminhos => new() { "administrador", "propria conta" };

    private Task<HttpResponseMessage> Editar(string caminho, string email)
        => caminho == "administrador" ? EditarPeloAdministrador(email) : EditarAPropriaConta(email);

    #region Até a confirmação, o antigo vale

    [Theory]
    [MemberData(nameof(Caminhos))]
    public async Task Email_novo_espera_a_confirmacao_e_o_link_vai_para_ele(string caminho)
    {
        var resposta = await Editar(caminho, "  maria.nova@example.com ");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal(("maria@example.com", true, "maria.nova@example.com"),
            (_maria.UseEmail, _maria.UseEmailConfirmed, _maria.UsePendingEmail));
        _api.Tokens.Received(1).CreateNewUserToken(Arg.Is<UserToken>(t => t.UtkUseId == 3 && t.UtkType == TipoTokenUsuario.ConfirmacaoEmail));
        Assert.Equal("maria.nova@example.com", LinkPublicado().Email);

        var conta = JsonDocument.Parse(await resposta.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(("maria@example.com", "maria.nova@example.com"),
            (conta.GetProperty("email").GetString(), conta.GetProperty("pendingEmail").GetString()));
    }

    [Fact]
    public async Task Ate_a_confirmacao_o_login_e_a_recuperacao_de_senha_usam_o_email_antigo()
    {
        await EditarAPropriaConta("maria.nova@example.com");
        _api.Fila.ClearReceivedCalls();
        using var anonimo = _api.CreateClient();

        var login = await anonimo.PostAsJsonAsync("/api/auth/v1/signin", new { userName = "maria", password = "Maria@1234" });
        await anonimo.PostAsJsonAsync("/api/auth/v1/forgot-password", new { login = "maria" });

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var chamada = Assert.Single(_api.Fila.ReceivedCalls());
        Assert.Equal("maria@example.com", Assert.IsType<PasswordResetVO>(chamada.GetArguments()[0]).Email);
    }

    [Fact]
    public async Task Confirmacao_troca_o_email_antigo_pelo_novo()
    {
        await EditarAPropriaConta("maria.nova@example.com");
        LinkGravado("token-da-troca");

        var resposta = await Confirmar("token-da-troca");

        Assert.Equal(HttpStatusCode.NoContent, resposta.StatusCode);
        Assert.Equal(("maria.nova@example.com", true, (string)null),
            (_maria.UseEmail, _maria.UseEmailConfirmed, _maria.UsePendingEmail));
        Assert.True(_maria.UseEmailConfirmedAt > new DateTime(2026, 12, 1));
    }

    [Fact]
    public async Task Email_novo_ja_confirmado_por_outro_e_recusado_na_confirmacao()
    {
        await EditarAPropriaConta("maria.nova@example.com");
        LinkGravado("token-da-troca");
        _api.Usuarios.Update(Arg.Is<User>(u => u.UseEmail == "maria.nova@example.com")).Throws(new DbUpdateException("Erro ao salvar.",
            new Exception("Cannot insert duplicate key row in object 'dbo.User' with unique index 'UQ_User_email'.")));

        await Recusa(await Confirmar("token-da-troca"), Repetido);
    }

    [Fact]
    public async Task Reenvio_manda_o_link_para_o_email_pendente()
    {
        await EditarAPropriaConta("maria.nova@example.com");
        _api.Fila.ClearReceivedCalls();
        using var anonimo = _api.CreateClient();

        var resposta = await anonimo.PostAsJsonAsync("/api/auth/v1/resend-confirmation", new { username = "maria" });

        Assert.Equal(HttpStatusCode.NoContent, resposta.StatusCode);
        Assert.Equal("maria.nova@example.com", LinkPublicado().Email);
    }

    #endregion

    #region Sem e-mail confirmado a preservar

    [Fact]
    public async Task Email_ainda_nao_confirmado_e_substituido_direto()
    {
        _maria.UseEmailConfirmed = false;
        _maria.UseEmailConfirmedAt = null;

        Assert.Equal(HttpStatusCode.OK, (await EditarPeloAdministrador("maria.certo@example.com")).StatusCode);

        Assert.Equal(("maria.certo@example.com", false, (string)null),
            (_maria.UseEmail, _maria.UseEmailConfirmed, _maria.UsePendingEmail));
        Assert.Equal("maria.certo@example.com", LinkPublicado().Email);
    }

    [Fact]
    public async Task Usuario_sem_email_recebe_o_novo_como_pendente_e_continua_entrando()
    {
        _maria.UseEmail = null;
        _maria.UseEmailConfirmed = false;
        _maria.UseEmailConfirmedAt = null;

        await EditarAPropriaConta("maria@example.com");
        using var anonimo = _api.CreateClient();
        var login = await anonimo.PostAsJsonAsync("/api/auth/v1/signin", new { userName = "maria", password = "Maria@1234" });

        Assert.Equal(((string)null, "maria@example.com"), (_maria.UseEmail, _maria.UsePendingEmail));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    #endregion

    #region Sem troca

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task Email_vazio_mantem_o_atual(string email)
    {
        Assert.Equal(HttpStatusCode.OK, (await EditarPeloAdministrador(email)).StatusCode);

        Assert.Equal(("maria@example.com", (string)null), (_maria.UseEmail, _maria.UsePendingEmail));
        NenhumEmailPublicado();
    }

    [Fact]
    public async Task Voltar_ao_email_atual_cancela_a_troca_pendente()
    {
        _maria.UsePendingEmail = "maria.nova@example.com";

        Assert.Equal(HttpStatusCode.OK, (await EditarAPropriaConta("MARIA@example.com")).StatusCode);

        Assert.Equal(("maria@example.com", (string)null), (_maria.UseEmail, _maria.UsePendingEmail));
        NenhumEmailPublicado();
    }

    [Fact]
    public async Task Repetir_o_email_pendente_nao_gera_outro_link()
    {
        _maria.UsePendingEmail = "maria.nova@example.com";

        Assert.Equal(HttpStatusCode.OK, (await EditarAPropriaConta("maria.nova@example.com")).StatusCode);

        NenhumEmailPublicado();
    }

    #endregion

    #region Recusas

    [Theory]
    [MemberData(nameof(Caminhos))]
    public async Task Email_invalido_e_recusado_sem_gravar(string caminho)
    {
        await Recusa(await Editar(caminho, "maria"), "Informe um e-mail válido.");

        _api.Usuarios.DidNotReceive().Update(Arg.Any<User>());
        Assert.Null(_maria.UsePendingEmail);
        NenhumEmailPublicado();
    }

    [Fact]
    public async Task Email_esperando_a_confirmacao_de_outro_usuario_e_recusado()
    {
        _api.Usuarios.Update(Arg.Any<User>()).Throws(new DbUpdateException("Erro ao salvar.",
            new Exception("Cannot insert duplicate key row in object 'dbo.User' with unique index 'UQ_User_pending_email'.")));

        await Recusa(await EditarPeloAdministrador("joao@example.com"), Repetido);

        NenhumEmailPublicado();
    }

    #endregion
}
