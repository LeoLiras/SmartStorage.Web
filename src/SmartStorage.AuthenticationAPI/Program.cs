using SmartStorage.AuthenticationAPI.Contract;
using SmartStorage.AuthenticationAPI.Contract.Tools;
using SmartStorage.AuthenticationAPI.Repositories;
using SmartStorage.AuthenticationAPI.Repositories.Implementations;
using SmartStorage.AuthenticationAPI.Services;
using SmartStorage.AuthenticationAPI.Services.Implementations;
using SmartStorage.AuthenticationAPI.Utils;
using SmartStorage.Configurations.Config;
using SmartStorage.Configurations.Config.RabbitMQ;
using SmartStorage.Shared.Config;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddSharedConfiguration();

// Add services to the container.

builder.Services.AddControllers();

builder.Services.AddHealthChecks();

builder.Services.AddApiVersioning();

builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<ICompanyRepository, CompanyRepository>();
builder.Services.AddScoped<IPasswordHasher, Sha256PasswordHasher>();
builder.Services.AddScoped<IUserAuthService, UserAuthServiceImplementation>();
builder.Services.AddScoped<ILoginService, LoginServiceImplementation>();
builder.Services.AddScoped<ICompanyService, CompanyServiceImplementation>();
builder.Services.AddScoped<ITokenGenerator, TokenGenerator>();
builder.Services.AddScoped<IUserTokenRepository, UserTokenRepository>();
builder.Services.AddScoped<IUserTokenService, UserTokenServiceImplementation>();
builder.Services.AddScoped<IUserEmailService, UserEmailServiceImplementation>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IFrontendLinks>(new FrontendLinks(builder.Configuration["Frontend:BaseUrl"]));

// Os e-mails de confirmação e de senha vão pela fila, sem esperar o SMTP (RF-40).
builder.Services.AddRabbitMQSender(builder.Configuration);

builder.Services.AddAnonymousRateLimit();

builder.Services.AddPolicyConfig("Blazor", ["https://localhost:4480"]);
builder.Services.AddAuthConfiguration(builder.Configuration);

builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddDatabase(builder.Configuration);
builder.Services.AddSwagger(Utils.apiName, Utils.apiDescription, Utils.apiVersion);

var app = builder.Build();

// Configure the HTTP request pipeline.

app.UseApiDefaults(Utils.apiName, Utils.apiVersion, "Blazor");

//app.UseHttpsRedirection();

app.UseCors("Blazor");

app.UseAuthentication();

app.UseAuthorization();

// Depois do UseRouting do UseApiDefaults, porque a política vai por endpoint ([EnableRateLimiting]).
app.UseRateLimiter();

app.MapControllers();

app.Run();
