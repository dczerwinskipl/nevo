using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.Logging;

namespace NEvo.Audit.EntityFramework;

/// <summary>One captured change of a recorded entity (keys of added entities are read at <c>SavedChanges</c>).</summary>
internal sealed class CapturedChange(EntityEntry entry, EntityState state, string entityType, List<string> changed,
    Dictionary<string, string>? values, string? key)
{
    public EntityEntry Entry { get; } = entry;

    public EntityState State { get; } = state;

    public string EntityType { get; } = entityType;

    public List<string> Changed { get; } = changed;

    public Dictionary<string, string>? Values { get; } = values;

    /// <summary>Known at capture for modified and deleted entities; for added ones it is read from the finalized entry.</summary>
    public string? Key { get; } = key;
}

/// <summary>Attribution and captures of one save in flight, applied only when the save succeeds.</summary>
internal sealed class PendingSave
{
    public int AttributedChanges { get; init; }

    public bool IncludesRecords { get; init; }

    public bool InOperation { get; init; }

    public List<CapturedChange> Captures { get; } = [];
}

internal static class ChangeCapture
{
    private const string Redacted = AuditRedaction.Redacted;

    public static CapturedChange Capture(EntityEntry entry, RecordedType recorded, ILogger logger)
    {
        var options = recorded.Options;
        var includeValues = options.ValuesIncluded;
        var state = entry.State;

        var properties = entry.Properties
            .Where(p => !IsExcluded(options, p.Metadata.Name))
            .Where(p => state != EntityState.Modified || p.IsModified)
            .ToList();
        var changed = properties.Select(p => p.Metadata.Name).ToList();

        Dictionary<string, string>? values = null;
        if (includeValues)
        {
            var redactAll = ShouldRedactAll(entry, recorded, options, logger);
            values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var property in properties)
            {
                var name = property.Metadata.Name;
                var redact = redactAll || options.IsRedacted(name);
                if (state is EntityState.Modified or EntityState.Deleted)
                {
                    values[$"old.{name}"] = redact ? Redacted : Format(property.OriginalValue);
                }

                if (state is EntityState.Added or EntityState.Modified)
                {
                    values[$"new.{name}"] = redact ? Redacted : Format(property.CurrentValue);
                }
            }
        }

        var key = state == EntityState.Added ? null : KeyOf(entry);
        return new CapturedChange(entry, state, entry.Metadata.ClrType.Name, changed, values, key);
    }

    /// <summary>
    /// Evaluates the per-entry predicate on the current and the original instance. When the original classification is
    /// unavailable (it cannot be materialized, the predicate throws, or the original values did not come from the store: the entity
    /// was attached, updated or removed without being loaded by a query of this context) the entry is
    /// redacted.
    /// </summary>
    private static bool ShouldRedactAll(EntityEntry entry, RecordedType recorded, IChangeRecordOptions options, ILogger logger)
    {
        if (!options.HasPredicate)
        {
            return false;
        }

        var state = entry.State;
        try
        {
            if (state is EntityState.Added or EntityState.Modified && options.EvaluatePredicate(entry.Entity))
            {
                return true;
            }

            if (state is EntityState.Modified or EntityState.Deleted)
            {
                if (!AuditContextState.Of(entry.Context).HasStoreOriginals(entry.Entity))
                {
                    logger.LogWarning(
                        "The original values of a {Entity} entry were not loaded from the store (attached, updated or detached entity); its audit values are redacted.",
                        entry.Metadata.ClrType.Name);
                    return true;
                }

                var original = entry.OriginalValues.ToObject();
                if (!recorded.Matches(original) || options.EvaluatePredicate(original))
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception, "The redaction predicate of {Entity} failed; the entry's audit values are redacted.", entry.Metadata.ClrType.Name);
            return true;
        }
    }

    private static bool IsExcluded(IChangeRecordOptions options, string name) => options.IsExcluded(name);

    public static string KeyOf(EntityEntry entry)
    {
        var key = entry.Metadata.FindPrimaryKey()
            ?? throw new AuditConfigurationException($"Entity type '{entry.Metadata.DisplayName()}' has no primary key; it cannot be recorded.");
        var parts = key.Properties.Select(p =>
        {
            var property = entry.Property(p.Name);
            if (property.IsTemporary)
            {
                throw new AuditConfigurationException(
                    $"The key '{p.Name}' of '{entry.Metadata.DisplayName()}' is still temporary after the save; the change cannot be recorded.");
            }

            var value = entry.State == EntityState.Deleted || entry.State == EntityState.Detached ? property.OriginalValue ?? property.CurrentValue : property.CurrentValue;
            return (p.Name, Value: Format(value));
        }).ToList();
        return parts.Count == 1 ? parts[0].Value : string.Join(",", parts.Select(p => $"{p.Name}={p.Value}"));
    }

    private static string Format(object? value) => value switch
    {
        null => "(null)",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty
    };
}
