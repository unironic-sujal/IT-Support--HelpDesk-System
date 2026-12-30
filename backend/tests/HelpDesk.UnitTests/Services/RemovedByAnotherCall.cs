using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HelpDesk.UnitTests.Services;

/// <summary>Refuses a save that removes rows, the way the database does when another call has just removed the same ones.</summary>
internal sealed class RemovedByAnotherCall : SaveChangesInterceptor
{
    public bool Active { get; set; }

    public int Refused { get; private set; }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Active && eventData.Context!.ChangeTracker.Entries().Any(entry => entry.State == EntityState.Deleted))
        {
            Refused++;
            throw new DbUpdateConcurrencyException("The row was already removed.");
        }

        return ValueTask.FromResult(result);
    }
}
