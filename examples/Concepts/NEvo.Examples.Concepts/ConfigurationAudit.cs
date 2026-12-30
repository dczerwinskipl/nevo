using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Transactions;
using static LanguageExt.Prelude;

namespace Shop.Configuration;

// ===================================================================================================================
// A1. Model: the audit table lives in the module's own DbContext (its own store, its own migrations)
// ===================================================================================================================
public sealed class Setting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public bool IsSecret { get; set; }
}

public sealed class SettingDraft                                       // not audited: unpublished drafts that expire
{
    public Guid Id { get; set; }
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed class FeatureFlag
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; }
}

public sealed class ConfigDbContext(DbContextOptions<ConfigDbContext> options) : DbContext(options)
{
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<FeatureFlag> FeatureFlags => Set<FeatureFlag>();
    public DbSet<SettingDraft> SettingDrafts => Set<SettingDraft>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Setting>().HasKey(s => s.Key);
        modelBuilder.Entity<FeatureFlag>().HasKey(f => f.Name);
        modelBuilder.Entity<SettingDraft>().HasKey(d => d.Id);
        modelBuilder.ApplyNevoAudit(schema: "config");                 // append-only audit table in this context
    }
}

public sealed class SettingNotFoundException(string key) : ResourceNotFoundException($"Setting '{key}' not found.");

public sealed class ManageConfiguration : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("configuration.manage", "Manage configuration"); }
public sealed class ReadConfigurationAudit : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("configuration.audit.read", "Read the configuration audit trail"); }

// ===================================================================================================================
// A2. Registration
// ===================================================================================================================
public static class AuditRegistration
{
    public static void Configure(WebApplicationBuilder builder)
    {
        builder.Services.AddDbContext<ConfigDbContext>(o => o.UseSqlite(builder.Configuration.GetConnectionString("Config")));
        builder.Services.AddEntityFrameworkTransactions<ConfigDbContext>(storeKey: "config");
        // Store selection: application work without an explicit store key runs on "config", so it is audited in the "config" log.
        // NEvo.Iam always passes "nevo-iam" explicitly; a single handler can still override with [Transactional(StoreKey = ...)].
        builder.Services.AddTransactionalExecution(o => o.DefaultStoreKey = "config");

        builder.Services.AddNevoAudit(audit => audit
            .Configure(o => o.ApplicationContext = "config-tool")
            .AddEntityFrameworkLog<ConfigDbContext>(log => log
                .RecordChangesOf<Setting>(c => c                        // "every change": one event per changed setting, automatically;
                                                                       // a Setting save outside an audited operation is rejected before SQL
                    .IncludeValues()                                   // old and new values, but never for secrets:
                    .RedactValuesWhen(s => s.IsSecret || AuditRedaction.IsSensitiveName(s.Key)))   // per entry, on original AND current values
                .RecordChangesOf<FeatureFlag>()                        // names of changed properties only (no values)
                .RequireAuditedOperation()                             // no change to this store outside an audited operation...
                .AllowOutsideOperation<ExpiredDraftCleanup>())         // ...except this one narrow maintenance path (A8)
            .AddMessageAudit(o => o.AuditAllCommands = true));        // every command on the "config" store is an audited operation
    }
}

// ===================================================================================================================
// A3. "Every change": nothing audit-related in the handler (AuditAllCommands + RecordChangesOf)
// ===================================================================================================================
[RequirePermission<ManageConfiguration>]
public sealed record ChangeSetting(string Key, string Value) : Command;

public sealed class ChangeSettingHandler(ConfigDbContext db) : ICommandHandler<ChangeSetting>
{
    // Success: the change and the event ("Setting.modified", target "<key>", old/new value) commit together.
    // Denied (no permission) / failed / rolled back / uncertain commit: one failure record after the final outcome.
    public async Task<Either<Exception, Unit>> HandleAsync(ChangeSetting command, IMessageContext context, CancellationToken ct)
    {
        var setting = await db.Settings.FindAsync([command.Key], ct);
        if (setting is null)
            return new SettingNotFoundException(command.Key);
        setting.Value = command.Value;
        return unit;
    }
}

// ===================================================================================================================
// A4. "Selected operations": an explicit operation name and a business event
// ===================================================================================================================
public sealed record RotateApiKey(string Client) : Command;

[Audited("configuration.rotate-api-key")]
public sealed class RotateApiKeyHandler(ConfigDbContext db, IAuditLog audit) : ICommandHandler<RotateApiKey>
{
    public Task<Either<Exception, Unit>> HandleAsync(RotateApiKey command, IMessageContext context, CancellationToken ct)
    {
        db.Settings.Add(new Setting { Key = $"api-key:{command.Client}", Value = Guid.NewGuid().ToString("N"), IsSecret = true });   // automatic event: values redacted
        audit.Record(new AuditEvent("api-key.rotated", Target: command.Client,
            Details: new Dictionary<string, string> { ["generation"] = "new" }));
        return UnitExt.DefaultEitherTask;
    }
}

// ===================================================================================================================
// A5. Direct use (no Messaging): an import job and an interactive service
// ===================================================================================================================
public sealed record SettingLine(string Key, string Value);

public sealed class SettingsImport(IAuditedExecutor audited, ConfigDbContext db)
{
    // One audited operation, one transaction: every changed Setting gets its automatic event; any Left rolls back and is
    // recorded as Failed after the rollback.
    public Task<Either<Exception, int>> ImportAsync(IReadOnlyList<SettingLine> lines, CancellationToken ct) =>
        audited.ExecuteAsync("configuration.import", async token =>
        {
            foreach (var line in lines)
            {
                var existing = await db.Settings.FindAsync([line.Key], token);
                if (existing is null)
                    db.Settings.Add(new Setting { Key = line.Key, Value = line.Value });
                else
                    existing.Value = line.Value;
            }
            return Right<Exception, int>(lines.Count);
        }, ct);
}

public sealed class FeatureFlagService(IAuditedExecutor audited, IAuthorizer authorizer)
{
    // Service-resolved: the flag store is resolved in the scope the engine chose; RequiresNew keeps the audited change even when
    // the caller later rolls back.
    public Task<Either<Exception, Unit>> ToggleAsync(string name, bool enabled, CancellationToken ct) =>
        authorizer.For<ManageConfiguration>().EnsureGrantedAsync(ct)
            .BindAsync(_ => audited.ExecuteAsync<ConfigDbContext, Unit>("configuration.toggle-flag", TransactionPolicy.RequiresNew,
                async (db, token) =>
                {
                    var flag = await db.FeatureFlags.FindAsync([name], token);
                    if (flag is null)
                        return Left<Exception, Unit>(new ResourceNotFoundException($"Flag '{name}' not found."));
                    flag.Enabled = enabled;
                    return Right<Exception, Unit>(unit);
                }, ct));
}

// ===================================================================================================================
// A6. Reading the audit trail with the authorization API (handle-free common path)
// ===================================================================================================================
public sealed record AuditLine(DateTimeOffset At, string Operation, string Action, AuditOutcome Outcome, string? ActorId, string? Details);

[RequirePermission<ReadConfigurationAudit>]
public sealed record GetSettingHistory(string Key, int Take) : Query<IReadOnlyList<AuditLine>>;

public sealed class GetSettingHistoryHandler(IAuthorizer authorizer, ConfigDbContext db) : IQueryHandler<GetSettingHistory, IReadOnlyList<AuditLine>>
{
    public Task<Either<Exception, IReadOnlyList<AuditLine>>> HandleAsync(GetSettingHistory query, IMessageContext context, CancellationToken ct) =>
        authorizer.For<ReadConfigurationAudit>().Query(db.AuditRecords())
            .Where(r => r.Target == query.Key)
            .OrderByDescending(r => r.RecordedAt)
            .Take(query.Take)
            .Select(r => new AuditLine(r.RecordedAt, r.Operation, r.Action, r.Outcome, r.ActorId, r.Details))
            .ToListAsync(ct);
}

// ===================================================================================================================
// A7. NEvo.Iam as a consumer (internal code, shown for orientation): same API, its own store and guards
// ===================================================================================================================
public sealed class IamStyleConsumer(IAuditedExecutor audited)
{
    // RequiresNew needs the service-resolved form (DEC-21): IAuditLog comes from the scope the engine opened.
    public Task<Either<Exception, Unit>> LockOutAsync(string userId, CancellationToken ct) =>
        audited.ExecuteAsync<IAuditLog, Unit>("iam.lockout", new TransactionPolicy(TransactionPropagation.RequiresNew, StoreKey: "nevo-iam"),
            (audit, token) =>
            {
                audit.Record(new AuditEvent("user.locked-out", Target: $"user:{userId}") { Outcome = AuditOutcome.Denied, ReasonCode = "lockout" });
                return UnitExt.DefaultEitherTask;
            }, ct);
}

// ===================================================================================================================
// A8. A permitted maintenance path outside audited operations (the store requires them): a write exemption
// ===================================================================================================================
public sealed class ExpiredDraftCleanup(TimeProvider time) : IAuditWriteExemption
{
    // Consulted only when no audited operation is open; it can never admit audit rows or recorded types (Setting, FeatureFlag).
    // Every pending change of the save must qualify, otherwise the whole save is rejected before SQL.
    public bool AllowsSave(AuditSaveRequest request) =>
        request.Changes.All(e => e.State == EntityState.Deleted && e.Entity is SettingDraft d && d.ExpiresAt < time.GetUtcNow());

    public bool AllowsCommand(AuditCommandRequest request) => false;     // no bulk DML outside audited operations
}

public sealed class DraftCleanupJob(ConfigDbContext db, TimeProvider time)
{
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var expired = await db.SettingDrafts.Where(d => d.ExpiresAt < now).ToListAsync(ct);
        db.SettingDrafts.RemoveRange(expired);
        return await db.SaveChangesAsync(ct);                            // admitted by ExpiredDraftCleanup; no audit record
    }
}
