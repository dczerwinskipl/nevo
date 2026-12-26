using NEvo.Authorization.Extensibility;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;

namespace NEvo.Authorization.Tests;

public static class InvoiceScopes
{
    public static readonly ScopeDimension<Guid> Company = new("company");
    public static readonly ScopeDimension<int> Region = new("region");
}

public sealed class ReadInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.read", "Read invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company);
}

public sealed class CreateInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.create", "Create invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company);
}

public sealed class UpdateInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.update", "Update invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company);
}

public sealed class ApproveInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.approve", "Approve invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company);
}

public sealed class ReadRegionInvoices : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.regional", "Regional").ScopedBy(InvoiceScopes.Company, InvoiceScopes.Region);
}

public sealed class ExportReports : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("reports.export", "Export reports");
}

// Intentionally bad definitions are generic type definitions: assembly scanning skips them; tests register closed forms.
internal sealed class DuplicateReadInvoices<T> : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.read", "Read invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company);
}

internal sealed class ConflictingReadInvoices<T> : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.read", "Different name");
}

internal sealed class BadIdPermission<T> : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("NotValid", "Bad");
}

internal sealed class ConflictingDimensionType<T> : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("other.thing", "Thing").ScopedBy(new ScopeDimension<string>("company"));
}

internal sealed class InternalAudit : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("internal.audit", "Audit");
}

internal sealed class DimensionRegistryFake(params PermissionDescriptor[] descriptors) : IPermissionRegistry
{
    public IReadOnlyCollection<PermissionDescriptor> All => descriptors;

    public LanguageExt.Option<PermissionDescriptor> Find(PermissionId id)
        => descriptors.FirstOrDefault(d => d.Id == id) is { } found ? found : LanguageExt.Option<PermissionDescriptor>.None;
}

internal sealed class StubProvider : IAccessProvider
{
    public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

    public Task<LanguageExt.Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
        => Task.FromResult<LanguageExt.Either<Exception, AccessSource>>(new AccessSource([], [], [], null));
}

internal sealed class OtherStubProvider : IAccessProvider
{
    public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

    public Task<LanguageExt.Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
        => Task.FromResult<LanguageExt.Either<Exception, AccessSource>>(new AccessSource([], [], [], null));
}

internal static class TestData
{
    public static readonly Guid CompanyA = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    public static readonly Guid CompanyB = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    public static readonly Guid CompanyC = Guid.Parse("cccccccc-0000-0000-0000-000000000003");

    public static string W(Guid id) => InvoiceScopes.Company.ToWire(id);

    public static ScopeConstraint Values(params string[] items) => new ScopeConstraint.Values(items.ToHashSet(StringComparer.Ordinal));

    public static ScopeConstraint Values(params Guid[] items) => Values(items.Select(W).ToArray());

    public static ScopeConstraint Unrestricted => new ScopeConstraint.Unrestricted();

    public static IReadOnlyDictionary<string, ScopeConstraint> C(params (string Dim, ScopeConstraint Constraint)[] items)
        => items.ToDictionary(i => i.Dim, i => i.Constraint);

    public static IReadOnlyDictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>> R(
        params (PermissionId Permission, IReadOnlyDictionary<string, ScopeConstraint> Constraints)[] items)
        => items.ToDictionary(i => i.Permission, i => i.Constraints);

    public static IReadOnlyDictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>> NoRestrictions { get; }
        = new Dictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>();

    public static PermissionId Id<T>() where T : IPermissionDefinition => T.Descriptor.Id;

    public static IPermissionRegistry Registry() => new DimensionRegistryFake(
        ReadInvoices.Descriptor, CreateInvoices.Descriptor, UpdateInvoices.Descriptor, ApproveInvoices.Descriptor,
        ReadRegionInvoices.Descriptor, ExportReports.Descriptor);
}

/// <summary>Minimal in-memory configuration section (avoids a Microsoft.Extensions.Configuration package reference).</summary>
internal sealed class FakeSection : IConfigurationSection
{
    private readonly Dictionary<string, FakeSection> _children = new(StringComparer.OrdinalIgnoreCase);

    public FakeSection(string path = "", string? value = null)
    {
        Path = path;
        Value = value;
        Key = path.Contains(':') ? path[(path.LastIndexOf(':') + 1)..] : path;
    }

    public string this[string key]
    {
        get => _children.TryGetValue(key, out var child) ? child.Value! : null!;
        set => Set(key, value);
    }

    public string Key { get; }
    public string Path { get; }
    public string? Value { get; set; }

    public FakeSection Set(string key, string? value)
    {
        var child = new FakeSection(string.IsNullOrEmpty(Path) ? key : $"{Path}:{key}", value);
        _children[key] = child;
        return child;
    }

    public FakeSection Array(string key, params string[] items)
    {
        var child = Set(key, null);
        for (var i = 0; i < items.Length; i++)
            child.Set(i.ToString(CultureInfo.InvariantCulture), items[i]);
        return child;
    }

    public FakeSection Section(string key)
    {
        if (!_children.TryGetValue(key, out var child))
            child = Set(key, null);
        return child;
    }

    public IEnumerable<IConfigurationSection> GetChildren() => _children.Values;

    public IChangeToken GetReloadToken() => throw new NotSupportedException();

    IConfigurationSection IConfiguration.GetSection(string key)
        => _children.TryGetValue(key, out var child) ? child : new FakeSection(string.IsNullOrEmpty(Path) ? key : $"{Path}:{key}");
}
