using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SmartStorage.MessageBus;

namespace SmartStorage.Configurations.Config.RabbitMQ
{
    public static class RabbitMQExtensions
    {
        public static IServiceCollection AddRabbitMQ(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<RabbitMQSettings>(configuration.GetSection("RabbitMQ"));

            services.AddSingleton(resolver => 
                resolver.GetRequiredService<Microsoft.Extensions.Options.IOptions<RabbitMQSettings>>().Value);

            return services;
        }

        // Para quem publica: a API core e a AuthenticationAPI. A EmailAPI só consome e fica no
        // AddRabbitMQ.
        public static IServiceCollection AddRabbitMQSender(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddRabbitMQ(configuration);

            services.AddSingleton<IRabbitMQMessageSender>(resolver =>
            {
                var settings = resolver.GetRequiredService<RabbitMQSettings>();
                return new RabbitMQMessageSender(settings.HostName, settings.UserName, settings.Password);
            });

            return services;
        }
    }
}
