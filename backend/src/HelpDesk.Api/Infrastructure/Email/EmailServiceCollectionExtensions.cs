namespace HelpDesk.Api.Infrastructure.Email;

public static class EmailServiceCollectionExtensions
{
    public static IServiceCollection AddHelpDeskEmail(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SmtpOptions>()
            .Bind(configuration.GetSection(SmtpOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<NotificationOptions>()
            .Bind(configuration.GetSection(NotificationOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IEmailService, MailKitEmailService>();
        services.AddSingleton<ChannelEmailOutbox>();
        services.AddSingleton<IEmailOutbox>(provider => provider.GetRequiredService<ChannelEmailOutbox>());
        services.AddHostedService<EmailDispatcher>();
        return services;
    }
}
