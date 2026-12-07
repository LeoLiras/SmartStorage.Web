using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using SmartStorage.Blazor.Authentication;
using SmartStorage.Blazor.Provider;
using SmartStorage.Blazor.Services;
using SmartStorage.Blazor.Utils.Variables;
using SmartStorage.Shared.VO;
using SmartStorage_Shared.VO;

namespace SmartStorage.Blazor.Tests;

/// <summary>
/// Sair e entrar não recarrega a página, e o estado global sobrevivia à troca de usuário: quem
/// entrava em seguida na mesma aba via os colaboradores da empresa de quem tinha saído.
/// </summary>
public class TrocaDeUsuarioTests
{
    private static readonly PropertyInfo[] Estado = typeof(VariablesExtensions).GetProperties().Where(p => p.CanWrite).ToArray();

    private readonly LocalStorageFalso storage = new();

    private readonly VariablesExtensions app = new()
    {
        Employees = [new EmployeeVO { Id = 1, Name = "Colaborador da outra empresa" }],
        ProductInStock = [new ProductVO { Id = 2 }],
        ProductEntries = [new EnterVO { Id = 3 }],
        Shelves = [new ShelfVO { Id = 4 }],
        Sales = [new SaleVO { Id = 5 }],
        ActualProduct = new ProductVO { Id = 2 },
        ActualEntry = new EnterVO { Id = 3 },
        User = new UserAccountVO { Id = 6, Username = "anterior" },
    };

    private static string Jwt()
    {
        static string Base64Url(string json)
            => Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        return $"{Base64Url("{}")}.{Base64Url("{\"unique_name\":\"seguinte\"}")}.assinatura";
    }

    private (AuthService Servico, AuthStateProvider Provedor) Monta(ApiFalsa api)
    {
        var provedor = new AuthStateProvider(storage);

        return (new AuthService(api.Cliente(), provedor, new SessionExpiration(), app), provedor);
    }

    // Por reflexão, para uma propriedade nova que fique fora do Clear() aparecer aqui.
    private static List<string> Preenchidas(VariablesExtensions app)
    {
        var novo = new VariablesExtensions();

        return Estado
            .Where(p => JsonSerializer.Serialize(p.GetValue(app)) != JsonSerializer.Serialize(p.GetValue(novo)))
            .Select(p => p.Name)
            .ToList();
    }

    [Fact]
    public void Clear_esvazia_todo_o_estado()
    {
        Assert.Equal(Estado.Select(p => p.Name), Preenchidas(app));

        app.Clear();

        Assert.Empty(Preenchidas(app));
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Sair_esvazia_o_estado_antes_de_avisar_as_telas(HttpStatusCode revoke)
    {
        var (servico, provedor) = Monta(new ApiFalsa().Responde(HttpMethod.Post, "api/auth/v1/revoke", "", revoke));
        List<string>? noAviso = null;
        provedor.AuthenticationStateChanged += _ => noAviso = Preenchidas(app);

        await servico.Logout();

        Assert.NotNull(noAviso);
        Assert.Empty(noAviso);
    }

    [Fact]
    public async Task Entrar_esvazia_o_estado_antes_de_avisar_as_telas()
    {
        var (servico, provedor) = Monta(new ApiFalsa().Responde(HttpMethod.Post, "api/auth/v1/signin",
            new { authenticated = true, accessToken = Jwt(), refreshToken = "refresh" }));
        List<string>? noAviso = null;
        provedor.AuthenticationStateChanged += _ => noAviso = Preenchidas(app);

        await servico.Login(new UserVO { Username = "seguinte", Password = "senha" });

        Assert.NotNull(noAviso);
        Assert.Empty(noAviso);
    }
}
