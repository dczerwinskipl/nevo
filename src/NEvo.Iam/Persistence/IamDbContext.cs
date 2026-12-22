using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using NEvo.EntityFramework.Transactions;
using NEvo.Iam.Operations;
using NEvo.Iam.Persistence;
using NEvo.Transactions.Extensibility;

namespace NEvo.Iam;

/// <summary>
/// The single IAM persistence and local transaction boundary (DEC-18). Schema <c>iam</c>; the model is composed from the
/// registered <see cref="IIamModelContributor"/>s. It exposes no entity sets: each module reads and writes only its own
/// entities through its own internal stores. Business modules never use it.
/// </summary>
public sealed class IamDbContext : DbContext
{
    private readonly IamModelExtension? _model;

    public IamDbContext(DbContextOptions<IamDbContext> options)
        : base(options)
    {
        _model = options.FindExtension<IamModelExtension>();
    }

    /// <summary>The coordinator of the DI scope that created this instance; null for read-only instances.</summary>
    internal IEfTransactionCoordinator? Coordinator { get; set; }

    /// <summary>The foundation's execution scope accessor: how the guards find the open IAM operation of the current flow.</summary>
    internal IExecutionScopeAccessor? ScopeAccessor { get; set; }

    /// <summary>The store this instance was enlisted under by the IAM registration; null when it was not enlisted.</summary>
    internal string? EnlistedStoreKey { get; set; }

    /// <summary>Read-only instances (IDbContextFactory) are never enlisted and never written.</summary>
    internal bool IsReadOnly { get; set; }

    internal IamTransactionMode Mode { get; set; } = IamTransactionMode.Operation;

    /// <summary>Attribution of the save in flight (SavingChanges → SavedChanges / SaveChangesFailed).</summary>
    internal IamPendingSave? PendingSave { get; set; }

    internal string ModelKey => _model?.Key ?? string.Empty;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(IamPersistence.Schema);
        foreach (var contributor in _model?.Contributors ?? [])
            contributor.Configure(modelBuilder);
    }
}

/// <summary>How the guard treats writes on an <see cref="IamDbContext"/> instance.</summary>
internal enum IamTransactionMode
{
    /// <summary>Security-managed writes need an open IAM operation and a coordinator transaction.</summary>
    Operation,

    /// <summary>Failure writer: only <c>Added</c> audit records with a failure outcome.</summary>
    AuditOnly
}
