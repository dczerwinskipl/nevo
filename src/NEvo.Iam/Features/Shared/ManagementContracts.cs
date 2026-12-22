namespace NEvo.Iam;

// Wire types shared by the IAM management slices (architecture §7). Each command and query lives in its own feature file
// (Features/Roles, Features/Access, Features/Catalog, Features/Audit) next to the handler that implements it. Wire types
// use string ids only.

/// <summary>Scope constraints by dimension id.</summary>
public sealed record ScopeDto(IReadOnlyDictionary<string, ScopeValueDto> Dimensions)
{
    /// <summary>No dimensions: the scope of an unscoped permission.</summary>
    public static ScopeDto None { get; } = new(new Dictionary<string, ScopeValueDto>());
}

/// <summary>Either a non-empty set of wire values or <see cref="Unrestricted"/> (explicitly all values), never both.</summary>
public sealed record ScopeValueDto(IReadOnlyList<string>? Values, bool Unrestricted)
{
    public static ScopeValueDto Of(params string[] values) => new(values, false);

    public static ScopeValueDto All { get; } = new(null, true);
}
