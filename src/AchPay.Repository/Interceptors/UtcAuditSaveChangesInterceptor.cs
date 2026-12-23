using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AchPay.Repository.Interceptors;

internal sealed class UtcAuditSaveChangesInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        ValidateEntries(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ValidateEntries(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static void ValidateEntries(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        foreach (EntityEntry entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            foreach (PropertyEntry property in entry.Properties)
            {
                if (property.CurrentValue is DateTimeOffset dto && dto.Offset != TimeSpan.Zero)
                {
                    throw new InvalidOperationException(
                        $"Entity '{entry.Metadata.ClrType.Name}' property '{property.Metadata.Name}' must use UTC offset (+00:00).");
                }
            }

            if (entry.Entity is AuditableEntity auditable)
            {
                bool hasRemovedAt = auditable.RemovedAt.HasValue;
                bool hasRemovedBy = !string.IsNullOrWhiteSpace(auditable.RemovedBy);
                if (hasRemovedAt != hasRemovedBy)
                {
                    throw new InvalidOperationException(
                        $"Entity '{entry.Metadata.ClrType.Name}' must set both RemovedAt and RemovedBy together when soft-deleting.");
                }
            }
        }
    }
}
