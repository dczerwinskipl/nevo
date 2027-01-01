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

        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            var property = entry.Metadata.FindProperty(EntityVersions.PropertyName);
            if (property?.FindAnnotation(EntityVersions.AnnotationName)?.Value is not true)
            {
                continue;
            }

            entry.Property(property).CurrentValue = Guid.NewGuid();
        }
    }
}
