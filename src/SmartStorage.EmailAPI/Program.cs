using SmartStorage.Configurations.Config;
using SmartStorage.Configurations.Config.RabbitMQ;
using SmartStorage.EmailAPI.Config;
using SmartStorage.EmailAPI.MessageConsumer;
using SmartStorage.EmailAPI.Repository;
using SmartStorage.EmailAPI.Repository.Interfaces;
using SmartStorage.EmailAPI.Utils;
using SmartStorage.Shared.Config;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddSharedConfiguration();

// Add services to the container.

builder.Services.AddControllers();

builder.Services.AddHealthChecks();
builder.Services.AddApiVersioning();

builder.Services.AddSwagger(Utils.apiName, Utils.apiDescription, Utils.apiVersion);
builder.Services.AddDatabase(builder.Configuration);
builder.Services.AddPolicyConfig("Blazor", ["https://localhost:4480"]);
builder.Services.AddAuthConfiguration(builder.Configuration);

builder.Services.AddExceptionHandler<ApiExceptionHandler>();

builder.Services.Configure<EmailSettings>(builder.Configuration.GetSection("Email"));

builder.Services.AddSingleton<ISmtpSender, SmtpSender>();
builder.Services.AddSingleton<IEmailRepository, EmailRepository>();

builder.Services.AddRabbitMQ(builder.Configuration);
builder.Services.AddHostedService<RabbitMQEmailConsumer>();

var app = builder.Build();

app.UseApiDefaults(Utils.apiName, Utils.apiVersion, "Blazor");

// Configure the HTTP request pipeline.

app.UseHttpsRedirection();

app.UseAuthorization();

app.MapControllers();

app.Run();
