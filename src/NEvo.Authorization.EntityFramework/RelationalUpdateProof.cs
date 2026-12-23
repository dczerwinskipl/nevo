using NEvo.Authorization.Extensibility;
using System.Linq.Expressions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Query;

namespace NEvo.Authorization;

/// <summary>
/// Model-aware, I/O-free proof that a bulk update cannot change any column read by a protected path (architecture §3b,
/// "Model-aware proof by the executor"). The mapping comes from the <c>EntityQueryRootExpression</c> of the source itself.
/// A column is identified by its schema-qualified table and name, regardless of the entity type or navigation that reached it.
/// </summary>
internal static class RelationalUpdateProof
{
    public static UpdateDisjointness Prove<T>(IQueryable<T> source, IReadOnlyList<ProtectedPath> protectedPaths, AuthorizedUpdatePlan<T> plan)
    {
        try
        {
            return ProveCore(source, protectedPaths, plan);
        }
        catch (UnprovableException ex)
        {
            return new UpdateDisjointness.Unprovable(ex.Message);
        }
        catch (Exception ex)
        {
            return new UpdateDisjointness.Unprovable($"the model metadata could not be read: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>The relational model of a runtime model, or <c>null</c> for a provider without one.</summary>
    internal static IRelationalModel? TryGetRelationalModel(IModel model)
    {
        try
        {
            return model.GetRelationalModel();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static UpdateDisjointness ProveCore<T>(IQueryable<T> source, IReadOnlyList<ProtectedPath> protectedPaths, AuthorizedUpdatePlan<T> plan)
    {
        var root = FindRoot(source.Expression);
        if (root.ClrType != typeof(T))
            throw new UnprovableException($"the source projects '{typeof(T).Name}' but its entity query root is '{root.DisplayName()}'");

        if (TryGetRelationalModel(root.Model) is null)
            throw new UnprovableException("the provider has no relational model (non-relational provider)");

        if (protectedPaths.FirstOrDefault(p => p.IsUnanalyzable) is { } unanalyzable)
            throw new UnprovableException($"a protected path is unanalyzable: {unanalyzable.UnanalyzableReason}");

        var reads = new List<(ProtectedPath Path, ColumnSet Columns)>();
        foreach (var path in protectedPaths)
        {
            var columns = new ColumnSet();
            var current = root;
            foreach (var segment in path.Segments)
            {
                if (current is null)
                    throw new UnprovableException($"the path '{path}' continues after a member that is not a navigation");

                current = Walk(current, Members(segment), columns, write: false);
            }

            reads.Add((path, columns));
        }

        var writes = new List<(LambdaExpression Target, ColumnSet Columns)>();
        foreach (var assignment in plan.Assignments)
        {
            var columns = new ColumnSet();
            Walk(root, Members(assignment.Target), columns, write: true);
            writes.Add((assignment.Target, columns));
        }

        RejectComputedOrTriggered(reads.Select(r => r.Columns), writes.Select(w => w.Columns));

        foreach (var (path, readColumns) in reads)
        {
            foreach (var (target, writeColumns) in writes)
            {
                if (readColumns.Keys.FirstOrDefault(writeColumns.Contains) is { } shared)
                    return new UpdateDisjointness.Overlap(path, target, shared);
            }
        }

        return new UpdateDisjointness.Proven();
    }

    private static IEntityType FindRoot(Expression expression)
    {
        var current = expression;
        while (true)
        {
            switch (current)
            {
                case EntityQueryRootExpression root when root.GetType() == typeof(EntityQueryRootExpression):
                    return root.EntityType;
                case QueryRootExpression root:
                    throw new UnprovableException($"the source root is a '{root.GetType().Name}' (raw SQL, function or other non-table query root), which the model cannot relate to table columns");
                case MethodCallExpression call when call.Arguments.Count > 0:
                    if (call.Method.Name.StartsWith("FromSql", StringComparison.Ordinal))
                        throw new UnprovableException("the source uses raw SQL, which the model cannot relate to table columns");
                    if (!IsRowPreserving(call.Method))
                        throw new UnprovableException($"the source applies '{call.Method.Name}', so it cannot be established that it still denotes the mapped entity");
                    current = call.Arguments[0];
                    break;
                case UnaryExpression { NodeType: ExpressionType.Quote or ExpressionType.Convert or ExpressionType.ConvertChecked } unary:
                    current = unary.Operand;
                    break;
                default:
                    throw new UnprovableException("the source has no entity query root");
            }
        }
    }

    private static readonly HashSet<string> RowPreserving = new(StringComparer.Ordinal)
    {
        "Where", "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "Skip", "Take", "Distinct", "Reverse",
        "AsNoTracking", "AsNoTrackingWithIdentityResolution", "AsTracking", "AsSplitQuery", "AsSingleQuery",
        "Include", "ThenInclude", "TagWith", "IgnoreQueryFilters"
    };

    /// <summary>Only operators known to keep the element type and the mapped entity (queryable or EF extensions).</summary>
    private static bool IsRowPreserving(System.Reflection.MethodInfo method)
        => method.IsStatic && RowPreserving.Contains(method.Name)
           && (method.DeclaringType == typeof(Queryable)
               || method.DeclaringType == typeof(EntityFrameworkQueryableExtensions)
               || method.DeclaringType == typeof(RelationalQueryableExtensions));

    private static void RejectComputedOrTriggered(IEnumerable<ColumnSet> reads, IEnumerable<ColumnSet> writes)
    {
        var readSets = reads.ToList();
        foreach (var column in readSets.SelectMany(s => s.Columns))
        {
            if (column.ComputedColumnSql is not null
                || column.PropertyMappings.Any(m => m.Property.GetComputedColumnSql() is not null
                                                    || m.Property.ValueGenerated.HasFlag(ValueGenerated.OnUpdate)))
                throw new UnprovableException($"the protected column '{ColumnSet.KeyOf(column)}' is computed or generated on update");
        }

        foreach (var table in readSets.Concat(writes).SelectMany(s => s.Columns).Select(c => c.Table).DistinctBy(t => (t.Schema, t.Name)))
        {
            var declared = table.Triggers.Any()
                           || table.EntityTypeMappings.Select(m => m.TypeBase).OfType<IEntityType>().Any(e => e.GetDeclaredTriggers().Any());
            if (declared)
                throw new UnprovableException($"the table '{ColumnSet.TableName(table)}' declares triggers, which may change columns the statement does not name");
        }
    }

    // ---- Member chains ----------------------------------------------------------------------------------------------

    private static List<Step> Members(LambdaExpression lambda)
    {
        var names = new List<Step>();
        var current = lambda.Body;
        while (true)
        {
            switch (current)
            {
                case MemberExpression { Expression: not null } member:
                    names.Add(new Step(member.Member.Name, member.Member));
                    current = member.Expression;
                    break;
                case UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs } unary:
                    if (unary.Method is not null)
                        throw new UnprovableException($"the conversion '{unary}' uses a user-defined operator, so the receiver cannot be established");
                    if (names.Count > 0)
                    {
                        if (names[^1].Cast is not null)
                            throw new UnprovableException($"the member path '{lambda}' converts one receiver more than once");
                        names[^1] = names[^1] with { Cast = unary.Type };
                    }

                    current = unary.Operand;
                    break;
                case MethodCallExpression { Method: { Name: nameof(EF.Property), DeclaringType: { } declaring } } call
                    when declaring == typeof(EF) && call.Arguments is [var owner, ConstantExpression { Value: string name }]:
                    names.Add(new Step(name, null));
                    current = owner;
                    break;
                case ParameterExpression parameter when parameter == lambda.Parameters[0] && names.Count > 0:
                    names.Reverse();
                    return names;
                default:
                    throw new UnprovableException($"the member path '{lambda}' cannot be resolved against the model");
            }
        }
    }

    /// <summary>
    /// Resolves every member of one chain. Returns the entity type a collection or reference navigation at the END of the
    /// chain leads to (the start of the next segment), otherwise <c>null</c>.
    /// </summary>
    private static IEntityType? Walk(IEntityType start, List<Step> members, ColumnSet columns, bool write)
    {
        RequireTable(start);
        ITypeBase current = start;

        for (var i = 0; i < members.Count; i++)
        {
            var name = members[i].Name;
            current = ApplyCast(current, members[i]);
            var last = i == members.Count - 1;

            switch (Find(current, members[i]))
            {
                case IProperty property:
                    columns.AddProperty(property);
                    return null;

                case INavigation navigation:
                    RequireTable(navigation.TargetEntityType);
                    if (write)
                    {
                        if (!navigation.TargetEntityType.IsOwned() || navigation.IsCollection)
                            throw new UnprovableException($"the update target navigates to '{name}', which is not an owned type");
                    }
                    else
                    {
                        columns.AddForeignKey(navigation.ForeignKey);
                    }

                    if (last && navigation.TargetEntityType.IsOwned())
                        columns.AddAll(navigation.TargetEntityType);

                    current = navigation.TargetEntityType;
                    if (last)
                        return navigation.TargetEntityType;
                    break;

                case ISkipNavigation skip:
                    if (write)
                        throw new UnprovableException($"the update target navigates through the many-to-many navigation '{name}'");
                    RequireTable(skip.TargetEntityType);
                    columns.AddForeignKey(skip.ForeignKey);
                    columns.AddForeignKey(skip.Inverse.ForeignKey);
                    current = skip.TargetEntityType;
                    if (last)
                        return skip.TargetEntityType;
                    break;

                case IComplexProperty complex:
                    current = complex.ComplexType;
                    if (last)
                    {
                        columns.AddAll(complex.ComplexType);
                        return null;
                    }

                    break;

                default:
                    throw new UnprovableException($"the member '{name}' cannot be resolved on '{current.DisplayName()}'");
            }
        }

        return null;
    }

    /// <summary><c>Member</c> is the CLR member read; <c>null</c> for <c>EF.Property</c>, which resolves by name.</summary>
    private readonly record struct Step(string Name, System.Reflection.MemberInfo? Member, Type? Cast = null);

    /// <summary>A cast to a mapped derived type selects that exact type; an unmapped or unrelated cast is unprovable.</summary>
    private static ITypeBase ApplyCast(ITypeBase current, Step step)
    {
        if (step.Cast is not { } cast || cast == current.ClrType)
            return current;
        if (cast.IsAssignableFrom(current.ClrType))
            return current;
        if (current is IEntityType entity && entity.GetDerivedTypes().FirstOrDefault(t => t.ClrType == cast) is { } derived)
            return derived;
        throw new UnprovableException($"the cast to '{cast.Name}' cannot be resolved against '{current.DisplayName()}'");
    }

    /// <summary>Exact lookup on the (cast) type and its bases; sibling or derived types are never searched.</summary>
    private static IPropertyBase? Find(ITypeBase type, Step step)
    {
        var name = step.Name;
        IPropertyBase? found = type is IEntityType entity
            ? (IPropertyBase?)entity.FindProperty(name) ?? (IPropertyBase?)entity.FindNavigation(name)
              ?? (IPropertyBase?)entity.FindSkipNavigation(name) ?? entity.FindComplexProperty(name)
            : (IPropertyBase?)type.FindProperty(name) ?? type.FindComplexProperty(name);

        if (found is not null && step.Member is { } member && !IsSameMember(found, member))
            throw new UnprovableException($"the CLR member '{member.DeclaringType?.Name}.{name}' is not the member '{found.Name}' of '{type.DisplayName()}' maps");
        return found;
    }

    private static bool IsSameMember(IPropertyBase mapped, System.Reflection.MemberInfo member)
    {
        System.Reflection.MemberInfo? candidate = member is System.Reflection.PropertyInfo ? mapped.PropertyInfo : member is System.Reflection.FieldInfo ? mapped.FieldInfo : null;
        return candidate is not null && candidate.MetadataToken == member.MetadataToken && candidate.Module == member.Module;
    }

    private static void RequireTable(IEntityType entity)
    {
        if (entity.GetViewName() is not null || entity.GetSqlQuery() is not null || entity.GetFunctionName() is not null)
            throw new UnprovableException($"'{entity.DisplayName()}' is mapped to a view, SQL query or function, which cannot be related to table columns");
        if (entity.GetTableName() is null)
            throw new UnprovableException($"'{entity.DisplayName()}' has no table mapping");
    }

    private sealed class UnprovableException(string message) : Exception(message);

    /// <summary>Columns by (schema-qualified table, name) identity.</summary>
    private sealed class ColumnSet
    {
        private readonly Dictionary<string, IColumn> _columns = new(StringComparer.Ordinal);
        private readonly HashSet<ITypeBase> _visited = [];

        public IEnumerable<string> Keys => _columns.Keys;

        public IEnumerable<IColumn> Columns => _columns.Values;

        public bool Contains(string key) => _columns.ContainsKey(key);

        public static string TableName(ITableBase table) => table.Schema is null ? table.Name : $"{table.Schema}.{table.Name}";

        public static string KeyOf(IColumn column) => $"{TableName(column.Table)}.{column.Name}";

        public void AddProperty(IProperty property)
        {
            var mappings = property.GetTableColumnMappings().ToList();
            if (mappings.Count == 0)
                throw new UnprovableException($"'{property.DeclaringType.DisplayName()}.{property.Name}' has no table column mapping");

            foreach (var mapping in mappings)
                _columns[KeyOf(mapping.Column)] = mapping.Column;
        }

        /// <summary>Dependent FK properties (shadow ones included) and the principal key properties.</summary>
        public void AddForeignKey(IForeignKey foreignKey)
        {
            foreach (var property in foreignKey.Properties)
                AddProperty(property);
            foreach (var property in foreignKey.PrincipalKey.Properties)
                AddProperty(property);
        }

        /// <summary>Every member of an owned or complex type (conservative when it is read or written as a whole).</summary>
        public void AddAll(ITypeBase type)
        {
            if (!_visited.Add(type))
                return;

            foreach (var property in type.GetProperties())
                AddProperty(property);
            foreach (var complex in type.GetComplexProperties())
                AddAll(complex.ComplexType);
            if (type is IEntityType entity)
            {
                foreach (var navigation in entity.GetNavigations().Where(n => !n.IsOnDependent && n.ForeignKey.IsOwnership))
                    AddAll(navigation.TargetEntityType);
            }
        }
    }
}
