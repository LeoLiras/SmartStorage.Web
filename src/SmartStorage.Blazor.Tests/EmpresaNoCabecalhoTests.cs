using System.Security.Claims;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using SmartStorage.Blazor.Authentication;
using SmartStorage.Blazor.Layout;
using SmartStorage.Blazor.Services.IServices;
using SmartStorage.Blazor.Utils.Cart;
using SmartStorage.Blazor.Utils.Variables;
using SmartStorage.Shared.Auth;
using Dialogo = SmartStorage.Blazor.Utils.ShowDialog.ShowDialog;

namespace SmartStorage.Blazor.Tests;

/// <summary>
/// O nome da empresa logada, que vem no token, aparece no topo e, em tela estreita, no menu (RF-36).
/// </summary>
public class EmpresaNoCabecalhoTests : BunitContext, IAsyncLifetime
{
    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    private Bunit.TestDoubles.BunitAuthorizationContext Monta()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton(Substitute.For<IAuthService>());
        Services.AddSingleton(new SessionExpiration());
        Services.AddSingleton(new VariablesExtensions());
        Services.AddSingleton(new Dialogo(Substitute.For<IDialogService>(), new SessionExpiration()));
        Services.AddScoped<SaleCart>();

        return AddAuthorization();
    }

    [Fact]
    public void Topo_mostra_a_empresa_o_usuario_e_o_papel()
    {
        Monta().SetAuthorized("maria").SetRoles(Role.Admin)
            .SetClaims(new Claim("unique_name", "maria"), new Claim(CompanyClaims.CompanyName, "Ferragens São João"));

        var cut = Render<MainLayout>();

        Assert.Equal("Ferragens São João · maria · Administrador", cut.Find(".app-user").TextContent.Trim());
        Assert.Equal("Ferragens São João", cut.Find(".app-user-company-name").GetAttribute("title"));
    }

    [Fact]
    public void Menu_mostra_a_empresa()
    {
        Monta().SetAuthorized("maria").SetRoles(Role.Client)
            .SetClaims(new Claim("unique_name", "maria"), new Claim(CompanyClaims.CompanyName, "Ferragens São João"));

        var cut = Render<NavMenu>();

        Assert.Equal("Ferragens São João", cut.Find(".app-nav-company").TextContent.Trim());
    }

    [Fact]
    public void Sem_login_nao_ha_empresa_no_topo_nem_no_menu()
    {
        Monta().SetNotAuthorized();

        var cut = Render<MainLayout>();

        Assert.Empty(cut.FindAll(".app-user, .app-nav-company"));
    }
}
