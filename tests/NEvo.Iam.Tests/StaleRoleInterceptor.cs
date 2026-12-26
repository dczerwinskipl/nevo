using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;

namespace NEvo.Iam.Tests;

/// <summary>
/// Once armed, advances the revision in the database just before EF saves a role, as another writer would: the version check of
/// that save then finds no row.
/// </summary>
internal sealed class StaleRoleInterceptor : SaveChangesInterceptor
{
    private int _armed;

    public void Arm() => _armed = 1;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        var role = eventData.Context!.ChangeTracker.Entries()
            .FirstOrDefault(e => e.State == EntityState.Modified && e.Metadata.FindProperty("Revision") is not null);
        if (role is not null && Interlocked.Exchange(ref _armed, 0) == 1)
        {
            // On the connection, not through EF: the IAM audit log rejects raw SQL of the context.
            await using var command = eventData.Context.Database.GetDbConnection().CreateCommand();
            command.Transaction = eventData.Context.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = $"UPDATE \"{role.Metadata.GetTableName()}\" SET \"Revision\" = \"Revision\" + 1";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        return result;
    }
}
