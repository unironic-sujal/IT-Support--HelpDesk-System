using HelpDesk.Api.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Data;

/// <summary>Applies migrations (waiting for SQL Server), loads the settings, then runs the seeder.</summary>
public sealed class DbInitializer(
    AppDbContext db,
    ISettingsService settings,
    IServiceProvider services,
    IConfiguration configuration,
    ILogger<DbInitializer> logger)
{
    private const int MaxAttempts = 10;

    /// <summary>
    /// Answers that waiting does not change: a wrong login or password (18456, 40532) and, on Azure SQL, an address or a network
    /// that is not allowed in (40615, 40914).
    /// </summary>
    private static readonly int[] RefusedByServer = [18456, 40532, 40615, 40914];

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await CheckAccessAsync(cancellationToken);
                await db.Database.MigrateAsync(cancellationToken);
                break;
            }
            catch (SqlException exception) when (RefusedByServer.Contains(exception.Number))
            {
                throw new InvalidOperationException(
                    $"The database server refused the connection (error {exception.Number}): {exception.Message} Check the server, the user and the password.",
                    exception);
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

    /// <summary>Migrating hides a refused login behind more than a minute of its own retries, so the door is tried first.</summary>
    private async Task CheckAccessAsync(CancellationToken cancellationToken)
    {
        const int databaseDoesNotExist = 4060;
        try
        {
            await using var connection = new SqlConnection(configuration.GetConnectionString("Default"));
            await connection.OpenAsync(cancellationToken);
        }
        catch (SqlException exception) when (exception.Number == databaseDoesNotExist)
        {
            // Migrating creates it.
        }
    }

    /// <summary>
    /// Creates (or updates) the login the running API uses, which can read and write rows but cannot change tables or the audit log.
    /// It cannot change a line of the sign-in history either, only delete old ones.
    /// Only the migration step has the administrator's login. Needs a database that allows contained users, as Azure SQL does.
    /// </summary>
    public async Task EnsureAppLoginAsync(CancellationToken cancellationToken = default)
    {
        var name = configuration["Database:AppUser"];
        var password = configuration["Database:AppPassword"];
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        // QUOTENAME answers NULL above 128 characters, which would skip the statement without an error.
        if (string.IsNullOrWhiteSpace(password) || password.Length > 128 || name.Length > 128)
        {
            throw new InvalidOperationException("Database:AppPassword must be set, and neither it nor Database:AppUser may be longer than 128 characters.");
        }

        await db.Database.ExecuteSqlRawAsync(
            """
            DECLARE @statement nvarchar(max) =
                CASE WHEN DATABASE_PRINCIPAL_ID(@name) IS NULL THEN N'CREATE USER ' ELSE N'ALTER USER ' END
                + QUOTENAME(@name) + N' WITH PASSWORD = ' + QUOTENAME(@password, '''') + N';'
                + N'ALTER ROLE db_datareader ADD MEMBER ' + QUOTENAME(@name) + N';'
                + N'ALTER ROLE db_datawriter ADD MEMBER ' + QUOTENAME(@name) + N';'
                + N'GRANT UPDATE ON OBJECT::dbo.RequestNumberSeq TO ' + QUOTENAME(@name) + N';'
                + N'DENY UPDATE, DELETE ON OBJECT::dbo.AuditEntries TO ' + QUOTENAME(@name) + N';'
                + N'DENY UPDATE ON OBJECT::dbo.SignInEvents TO ' + QUOTENAME(@name) + N';';
            EXEC sp_executesql @statement;
            """,
            [new SqlParameter("@name", name), new SqlParameter("@password", password)],
            cancellationToken);

        logger.LogInformation("The login of the running API is ready.");
    }
}
