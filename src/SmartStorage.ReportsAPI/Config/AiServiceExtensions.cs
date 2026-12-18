using SmartStorage.ReportsAPI.Services;
using SmartStorage.ReportsAPI.Services.IServices;

namespace SmartStorage.ReportsAPI.Config
{
    public static class AiServiceExtensions
    {
        // O gateway corta a requisição do PDF em 90 s, e montar o arquivo também gasta desse tempo.
        public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

        public static IServiceCollection AddAiService(this IServiceCollection services, IConfiguration configuration)
        {
            if (!Uri.TryCreate(configuration["ServiceUrls:AIAPI"], UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
                throw new InvalidOperationException("ServiceUrls:AIAPI não configurada ou inválida.");

            services.AddHttpContextAccessor();
            services.AddHttpClient<IAiService, AiService>(client =>
            {
                client.BaseAddress = url;
                client.Timeout = Timeout;
            });

            return services;
        }
    }
}
