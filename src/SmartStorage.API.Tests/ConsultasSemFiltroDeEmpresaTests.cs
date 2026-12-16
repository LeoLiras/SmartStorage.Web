using System.Text.RegularExpressions;

namespace SmartStorage.API.Tests;

/// <summary>
/// Um IgnoreQueryFilters() fora do lugar vaza dados de uma empresa para outra sem dar erro
/// (RN-32, D-41). Uso novo precisa entrar aqui e no CLAUDE.md, com o motivo.
/// </summary>
public class ConsultasSemFiltroDeEmpresaTests
{
    private static readonly string[] Permitidas =
    [
        "UserRepository.Admins",
        "UserRepository.FindByEmail",
        "UserRepository.FindByUsername",
        "UserRepository.FindUserTokenOwner",
        "UserSessionStore.FindAsync"
    ];

    private static readonly Regex Metodo = new(@"^\s*(?:public|private|protected|internal)\b[^=;]*?\b(\w+)\(");

    // Lê o código versionado, e não o assembly: a chamada pode estar em qualquer projeto da solution.
    private static DirectoryInfo PastaDaSolution()
    {
        var pasta = new DirectoryInfo(AppContext.BaseDirectory);

        while (pasta is not null && !File.Exists(Path.Combine(pasta.FullName, "SmartStorageWeb.sln")))
            pasta = pasta.Parent;

        Assert.NotNull(pasta);

        return pasta;
    }

    private static IEnumerable<string> ArquivosDoCodigo()
    {
        var raiz = PastaDaSolution().FullName;

        return Directory.EnumerateFiles(raiz, "*.cs", SearchOption.AllDirectories)
            .Where(arquivo => !Path.GetRelativePath(raiz, arquivo).Split(Path.DirectorySeparatorChar)
                .Any(trecho => trecho is "bin" or "obj" || trecho.EndsWith(".Tests")));
    }

    // Uma entrada por chamada, e não por método: uma segunda chamada no mesmo método também aparece.
    private static IEnumerable<string> Usos(string classe, IEnumerable<string> linhas)
    {
        var metodo = "";

        foreach (var linha in linhas.Where(l => !l.TrimStart().StartsWith("//")))
        {
            if (Metodo.Match(linha) is { Success: true } declaracao)
                metodo = declaracao.Groups[1].Value;

            foreach (var _ in Regex.Matches(linha, "IgnoreQueryFilters"))
                yield return $"{classe}.{metodo}";
        }
    }

    [Fact]
    public void So_as_consultas_permitidas_ignoram_o_filtro_de_empresa()
    {
        var usos = ArquivosDoCodigo()
            .SelectMany(arquivo => Usos(Path.GetFileNameWithoutExtension(arquivo), File.ReadLines(arquivo)))
            .Order(StringComparer.Ordinal);

        Assert.Equal(Permitidas, usos);
    }

    [Fact]
    public void As_consultas_permitidas_estao_documentadas_no_CLAUDE_md()
    {
        var documento = File.ReadAllText(Path.Combine(PastaDaSolution().Parent!.FullName, "CLAUDE.md"));

        Assert.All(Permitidas, consulta => Assert.Contains($"`{consulta}`", documento));
    }
}
