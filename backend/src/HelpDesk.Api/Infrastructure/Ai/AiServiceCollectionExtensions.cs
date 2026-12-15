using Microsoft.Extensions.Options;

namespace HelpDesk.Api.Infrastructure.Ai;

public static class AiServiceCollectionExtensions
{
    public static IServiceCollection AddHelpDeskAi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AiOptions>()
            .Bind(configuration.GetSection(AiOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<RuleBasedAiProvider>();
        services.AddKeyedSingleton<IAiProvider>(
            RuleBasedAiProvider.Name,
            (provider, _) => provider.GetRequiredService<RuleBasedAiProvider>());

        // The Gemini adapter is always registered. It is used only when Ai:Provider is "Gemini", and without a key
        // every call fails into the rule-based fallback.
        services.AddHttpClient(GeminiAiProvider.HttpClientName, (provider, client) =>
        {
            var settings = provider.GetRequiredService<IOptions<AiOptions>>().Value;
            var endpoint = string.IsNullOrWhiteSpace(settings.Endpoint) ? GeminiAiProvider.DefaultEndpoint : settings.Endpoint.Trim();
            client.BaseAddress = new Uri(endpoint.EndsWith('/') ? endpoint : endpoint + "/");
            client.Timeout = TimeSpan.FromSeconds(Math.Max(Math.Max(settings.TimeoutSeconds, Math.Max(settings.DigestTimeoutSeconds, settings.AssistantTimeoutSeconds)), 1) + 5);
        });
        services.AddKeyedSingleton<IAiProvider>(
            GeminiAiProvider.Name,
            (provider, _) => new GeminiAiProvider(provider.GetRequiredService<IHttpClientFactory>(), provider.GetRequiredService<IOptions<AiOptions>>()));

        services.AddSingleton<IAiService, AiService>();
        return services;
    }
}
