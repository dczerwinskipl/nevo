using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NEvo.Core;
using NEvo.Transactions;

namespace NEvo.EntityFramework;

public static class EntityVersions
{
    internal const string PropertyName = "Version";
    internal const string AnnotationName = "NEvo:EntityVersion";

    /// <summary>Gives the entity a version outside its class: new with each stored change, and checked by each write.</summary>
    public static PropertyBuilder<Guid> HasVersion<TEntity>(this EntityTypeBuilder<TEntity> entity) where TEntity : class
    {
        Check.Null(entity);
        return entity.Property<Guid>(PropertyName)
            .IsConcurrencyToken()
            .ValueGeneratedNever()
            .HasAnnotation(AnnotationName, true);
    }

    public static Guid VersionOf<TEntity>(this DbContext db, TEntity entity) where TEntity : class
    {
        var entry = TrackedVersionedEntry(db, entity);
        return entry.Property<Guid>(PropertyName).CurrentValue;
    }

    /// <summary>The entity, when its present version is <paramref name="seen"/>. Otherwise an <see cref="OutdatedVersionException"/>.</summary>
    public static Either<Exception, TEntity> RequireVersion<TEntity>(this DbContext db, TEntity entity, Guid seen) where TEntity : class
    {
        var entry = TrackedVersionedEntry(db, entity);
        var current = entry.Property<Guid>(PropertyName).CurrentValue;
        return current == seen
            ? Either<Exception, TEntity>.Right(entity)
            : Either<Exception, TEntity>.Left(new OutdatedVersionException());
    }

    private static EntityEntry<TEntity> TrackedVersionedEntry<TEntity>(DbContext db, TEntity entity) where TEntity : class
    {
        Check.Null(db);
        Check.Null(entity);

        var entry = db.Entry(entity);
        var property = entry.Metadata.FindProperty(PropertyName);
        if (property?.FindAnnotation(AnnotationName)?.Value is not true)
        {
            throw new InvalidOperationException(
                $"Entity '{typeof(TEntity).Name}' is not configured with {nameof(HasVersion)}.");
        }

        if (entry.State == EntityState.Detached)
        {
            throw new InvalidOperationException(
                $"Entity '{typeof(TEntity).Name}' is not tracked by '{db.GetType().Name}'.");
        }

        return entry;
    }
}

/// <summary>
/// Assigns a new random shadow <c>Version</c> whenever an entity configured with <see cref="EntityVersions.HasVersion{TEntity}"/>
/// is inserted or modified. Unchanged entities and entities without <c>HasVersion</c> are untouched.
/// </summary>
internal sealed class EntityVersionInterceptor : SaveChangesInterceptor
{
    public static readonly EntityVersionInterceptor Instance = new();

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        AdvanceVersions(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        AdvanceVersions(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private static void AdvanceVersions(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var entries = context.ChangeTracker.Entries().ToList();
        var toAdvance = new System.Collections.Generic.HashSet<EntityEntry>();

        foreach (var entry in entries)
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            if (entry.State is EntityState.Added or EntityState.Modified && HasVersionAnnotation(entry))
            {
                toAdvance.Add(entry);
            }

            if (entry.Metadata.IsOwned())
            {
                var owner = FindOwner(entry, entries);
                while (owner is not null)
                {
                    if (owner.State is EntityState.Added or EntityState.Modified or EntityState.Unchanged
                        && HasVersionAnnotation(owner))
                    {
                        toAdvance.Add(owner);
                        break;
                    }

                    owner = owner.Metadata.IsOwned() ? FindOwner(owner, entries) : null;
                }
            }
        }

        foreach (var entry in toAdvance)
        {
            entry.Property(EntityVersions.PropertyName).CurrentValue = Guid.NewGuid();
        }
    }

    private static bool HasVersionAnnotation(EntityEntry entry)
        => entry.Metadata.FindProperty(EntityVersions.PropertyName)
            ?.FindAnnotation(EntityVersions.AnnotationName)?.Value is true;

    private static EntityEntry? FindOwner(EntityEntry owned, List<EntityEntry> entries)
    {
        var ownership = owned.Metadata.FindOwnership();
        if (ownership is null)
        {
            return null;
        }

        var fkProps = ownership.Properties;
        var pkProps = ownership.PrincipalKey.Properties;
        var principalType = ownership.PrincipalEntityType;

        var fkValues = new object?[fkProps.Count];
        for (var i = 0; i < fkProps.Count; i++)
        {
            var prop = owned.Property(fkProps[i]);
            fkValues[i] = owned.State == EntityState.Deleted ? prop.OriginalValue : prop.CurrentValue;
        }

        foreach (var candidate in entries)
        {
            if (!principalType.IsAssignableFrom(candidate.Metadata))
            {
                continue;
            }

            var match = true;
            for (var i = 0; i < pkProps.Count; i++)
            {
                var pkProp = candidate.Property(pkProps[i]);
                var pkValue = candidate.State == EntityState.Deleted ? pkProp.OriginalValue : pkProp.CurrentValue;
                if (!Equals(fkValues[i], pkValue))
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return candidate;
            }
        }

        return null;
    }
}
