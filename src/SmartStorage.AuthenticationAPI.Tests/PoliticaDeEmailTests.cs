using SmartStorage.Shared.Validation;

namespace SmartStorage.AuthenticationAPI.Tests;

public class PoliticaDeEmailTests
{
    [Theory]
    [InlineData("maria@example.com")]
    [InlineData("  maria.souza+estoque@empresa.com.br  ")]
    public void Endereco_valido_e_aceito(string email)
    {
        Assert.Null(EmailPolicy.Validate(email));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Endereco_ausente_e_obrigatorio(string email)
    {
        Assert.Equal("O e-mail é obrigatório.", EmailPolicy.Validate(email));
    }

    [Theory]
    [InlineData("maria")]
    [InlineData("maria@")]
    [InlineData("@example.com")]
    [InlineData("maria souza@example.com")]
    [InlineData("Maria <maria@example.com>")]
    [InlineData("maria@example.com, joao@example.com")]
    public void Endereco_invalido_e_recusado(string email)
    {
        Assert.Equal("Informe um e-mail válido.", EmailPolicy.Validate(email));
    }

    // 64 + "@" + três rótulos de 60 com os pontos (183) = 248; o último rótulo completa o tamanho.
    private static string Endereco(int tamanho) =>
        new string('a', 64) + "@" + string.Join(".", Enumerable.Repeat(new string('b', 60), 3)) + "." + new string('c', tamanho - 248);

    [Fact]
    public void Endereco_vai_ate_254_caracteres()
    {
        Assert.Equal(254, Endereco(254).Length);
        Assert.Null(EmailPolicy.Validate(Endereco(254)));
        Assert.Equal("Informe um e-mail válido.", EmailPolicy.Validate(Endereco(255)));
    }
}
