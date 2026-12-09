using System.Buffers.Text;
using NSubstitute;
using SmartStorage.AuthenticationAPI.Repositories;
using SmartStorage.AuthenticationAPI.Services.Implementations;
using SmartStorage.Shared.Enum;
using SmartStorage_Shared.Model;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// O link enviado por e-mail (RN-36): o token só existe no link, o banco guarda o hash, e o link
/// vale uma vez, no prazo e para o tipo dele.
/// </summary>
public class TokenDeEmailTests
{
    private sealed class RelogioFixo(DateTime agora) : TimeProvider
    {
        public DateTime Agora { get; set; } = agora;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(Agora, DateTimeKind.Utc));
    }

    private static readonly DateTime Agora = new(2026, 12, 9, 10, 0, 0);

    private readonly IUserTokenRepository _repositorio = Substitute.For<IUserTokenRepository>();

    private readonly RelogioFixo _relogio = new(Agora);

    private readonly List<UserToken> _gravados = new();

    public TokenDeEmailTests()
    {
        _repositorio.CreateNewUserToken(Arg.Do<UserToken>(_gravados.Add)).Returns(c => c.Arg<UserToken>());
        _repositorio.FindUserTokenByHash(Arg.Any<string>())
            .Returns(c => _gravados.SingleOrDefault(t => t.UtkHash == c.Arg<string>()));
        _repositorio.MarkUserTokenUsed(Arg.Any<long>(), Arg.Any<DateTime>()).Returns(true);
    }

    private UserTokenServiceImplementation Servico() => new(_repositorio, _relogio);

    [Theory]
    [InlineData(TipoTokenUsuario.ConfirmacaoEmail, 24 * 60)]
    [InlineData(TipoTokenUsuario.RedefinicaoSenha, 30)]
    public void Token_gerado_tem_32_bytes_aleatorios_em_base64url_e_o_prazo_do_tipo(TipoTokenUsuario tipo, int minutos)
    {
        var token = Servico().IssueUserToken(42, tipo);
        var outro = Servico().IssueUserToken(42, tipo);

        Assert.Equal(32, Base64Url.DecodeFromChars(token).Length);
        Assert.DoesNotContain('+', token);
        Assert.DoesNotContain('/', token);
        Assert.DoesNotContain('=', token);
        Assert.NotEqual(token, outro);

        var gravado = _gravados[0];
        Assert.Equal((42L, tipo), (gravado.UtkUseId, gravado.UtkType));
        Assert.Equal(Agora, gravado.UtkCreatedAt);
        Assert.Equal(Agora.AddMinutes(minutos), gravado.UtkExpiresAt);
        Assert.Null(gravado.UtkUsedAt);
    }

    [Fact]
    public void Banco_guarda_so_o_hash_do_token()
    {
        var token = Servico().IssueUserToken(42, TipoTokenUsuario.ConfirmacaoEmail);

        var gravado = Assert.Single(_gravados);
        Assert.Matches("^[0-9a-f]{64}$", gravado.UtkHash);
        Assert.DoesNotContain(token, gravado.UtkHash);
        Assert.Equal(UserTokenServiceImplementation.Hash(token), gravado.UtkHash);
    }

    [Fact]
    public void Token_valido_e_aceito_uma_vez_e_marcado_como_usado_agora()
    {
        var token = Servico().IssueUserToken(42, TipoTokenUsuario.RedefinicaoSenha);
        _relogio.Agora = Agora.AddMinutes(29);

        var usado = Servico().ConsumeUserToken(token, TipoTokenUsuario.RedefinicaoSenha);

        Assert.NotNull(usado);
        Assert.Equal(42L, usado.UtkUseId);
        Assert.Equal(Agora.AddMinutes(29), usado.UtkUsedAt);
        _repositorio.Received(1).MarkUserTokenUsed(usado.UtkId, Agora.AddMinutes(29));
    }

    [Theory]
    [InlineData(TipoTokenUsuario.ConfirmacaoEmail, 24 * 60)]
    [InlineData(TipoTokenUsuario.RedefinicaoSenha, 30)]
    public void Token_vencido_e_recusado(TipoTokenUsuario tipo, int minutos)
    {
        var token = Servico().IssueUserToken(42, tipo);
        _relogio.Agora = Agora.AddMinutes(minutos);

        Assert.Null(Servico().ConsumeUserToken(token, tipo));
        _repositorio.DidNotReceiveWithAnyArgs().MarkUserTokenUsed(default, default);
    }

    [Fact]
    public void Token_ja_usado_e_recusado()
    {
        var token = Servico().IssueUserToken(42, TipoTokenUsuario.ConfirmacaoEmail);
        _gravados[0].UtkUsedAt = Agora.AddMinutes(1);

        Assert.Null(Servico().ConsumeUserToken(token, TipoTokenUsuario.ConfirmacaoEmail));
        _repositorio.DidNotReceiveWithAnyArgs().MarkUserTokenUsed(default, default);
    }

    [Fact]
    public void De_dois_usos_ao_mesmo_tempo_so_o_que_marcou_o_banco_e_aceito()
    {
        var token = Servico().IssueUserToken(42, TipoTokenUsuario.ConfirmacaoEmail);
        _repositorio.MarkUserTokenUsed(Arg.Any<long>(), Arg.Any<DateTime>()).Returns(false);

        Assert.Null(Servico().ConsumeUserToken(token, TipoTokenUsuario.ConfirmacaoEmail));
    }

    [Theory]
    [InlineData(TipoTokenUsuario.ConfirmacaoEmail, TipoTokenUsuario.RedefinicaoSenha)]
    [InlineData(TipoTokenUsuario.RedefinicaoSenha, TipoTokenUsuario.ConfirmacaoEmail)]
    public void Token_de_outro_tipo_e_recusado(TipoTokenUsuario emitido, TipoTokenUsuario usado)
    {
        var token = Servico().IssueUserToken(42, emitido);

        Assert.Null(Servico().ConsumeUserToken(token, usado));
        _repositorio.DidNotReceiveWithAnyArgs().MarkUserTokenUsed(default, default);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    [InlineData("token-que-nunca-existiu")]
    public void Token_vazio_ou_inexistente_e_recusado(string token)
    {
        Servico().IssueUserToken(42, TipoTokenUsuario.ConfirmacaoEmail);

        Assert.Null(Servico().ConsumeUserToken(token, TipoTokenUsuario.ConfirmacaoEmail));
    }
}
