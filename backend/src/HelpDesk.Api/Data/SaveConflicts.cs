using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Data;

/// <summary>
/// What a refused save says about two people acting at the same moment. A service checks first and then saves, so both can pass the
/// check; the database lets one of them through and refuses the other here.
/// </summary>
public static class SaveConflicts
{
    /// <summary>A row with the same unique value was saved a moment before (SQL Server errors 2601 and 2627).</summary>
    public static bool IsDuplicateKey(this DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    /// <summary>A duplicate, or a row that was changed or removed after it was read.</summary>
    public static bool IsSaveConflict(this DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException || exception.IsDuplicateKey();
}
