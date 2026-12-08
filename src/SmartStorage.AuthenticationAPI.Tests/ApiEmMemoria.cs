using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SmartStorage.AuthenticationAPI.Repositories;

namespace SmartStorage.AuthenticationAPI.Tests;

/// <summary>
/// Sobe a AuthenticationAPI inteira em memória, com os repositórios trocados por falsos.
/// </summary>
public class ApiEmMemoria : WebApplicationFactory<Program>
{
    public IUserRepository Usuarios { get; } = Substitute.For<IUserRepository>();

    public ICompanyRepository Empresas { get; } = Substitute.For<ICompanyRepository>();

    // O falso responderia false, e todo login cairia na recusa de empresa inativa.
    public ApiEmMemoria() => Usuarios.IsCompanyActive(Arg.Any<int>()).Returns(true);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // O appsettings.Shared.json só existe na pasta de saída, copiado pelo SmartStorage.Configurations;
        // na raiz padrão da factory, a pasta do código da API, o AddSharedConfiguration não o acha.
        builder.UseContentRoot(AppContext.BaseDirectory);

        // UseSetting, e não ConfigureAppConfiguration: o Program lê o segredo ainda no builder,
        // antes do Build, e o AddAuthConfiguration lança se ele estiver vazio.
        builder.UseSetting("TokenConfigurations:Secret", "segredo-dos-testes-com-pelo-menos-32-bytes");
        builder.UseSetting("ConnectionStrings:SqlServerConnection", "Server=nenhum;Database=nenhum");

        builder.ConfigureTestServices(services =>
        {
            services.AddScoped(_ => Usuarios);
            services.AddScoped(_ => Empresas);

            // Sem banco, a checagem da sessão recusaria todo token; ela tem os próprios testes no
            // SmartStorage.Configurations.Tests, e aqui os tokens montados à mão nem levam carimbo.
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme,
                options => options.Events.OnTokenValidated = _ => Task.CompletedTask);
        });
    }
}
