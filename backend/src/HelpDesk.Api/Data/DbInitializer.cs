using HelpDesk.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Data;

/// <summary>Applies migrations (waiting for SQL Server), loads the settings, then runs the seeder.</summary>
public sealed class DbInitializer(
    AppDbContext db,
    ISettingsService settings,
    IServiceProvider services,
    ILogger<DbInitializer> logger)
{
    private const int MaxAttempts = 10;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await db.Database.MigrateAsync(cancellationToken);
                break;
            }
            catch (Exception exception) when (attempt < MaxAttempts && exception is not OperationCanceledException)
            {
                logger.LogWarning(
                    "Database is not ready (attempt {Attempt} of {MaxAttempts}): {Reason}. Retrying in 3 seconds.",
                    attempt,
                    MaxAttempts,
                    exception.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
            }
        }

        await settings.LoadAsync(cancellationToken);
        await services.GetRequiredService<DbSeeder>().SeedAsync(cancellationToken);

        logger.LogInformation("Database migrated and seeded.");
    }
}
