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
        services.AddSingleton<IAiService, AiService>();
        return services;
    }
}
