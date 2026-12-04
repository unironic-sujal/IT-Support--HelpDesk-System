using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Data;

/// <summary>Applies migrations (waiting for SQL Server to be ready) and then runs the seeder.</summary>
public sealed class DbInitializer(AppDbContext db, DbSeeder seeder, ILogger<DbInitializer> logger)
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

        await seeder.SeedAsync(cancellationToken);
        logger.LogInformation("Database migrated and seeded.");
    }
}
