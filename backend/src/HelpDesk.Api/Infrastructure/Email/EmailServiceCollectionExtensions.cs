namespace HelpDesk.Api.Infrastructure.Email;

public static class EmailServiceCollectionExtensions
{
    public static IServiceCollection AddHelpDeskEmail(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SmtpOptions>()
            .Bind(configuration.GetSection(SmtpOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IEmailService, MailKitEmailService>();
        return services;
    }
}
