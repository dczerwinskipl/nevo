using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Transactions;
using Shop.Configuration.Domain;
using Shop.Configuration.Persistence;

namespace Shop.Hosts;

/// <summary>A host of the configuration tool: its store and what is audited there.</summary>
public static class ConfigurationHost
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
                .AllowOutsideOperation<ExpiredDraftCleanup>())         // ...except this one narrow maintenance path (see ExpiredDraftCleanup)
            .AddMessageAudit(o => o.AuditAllCommands = true));        // every command on the "config" store is an audited operation
    }
}
