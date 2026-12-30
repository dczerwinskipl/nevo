using System.Reflection;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NEvo.Core;
using NEvo.Ddd;

namespace Microsoft.EntityFrameworkCore;

/// <summary>Model conventions for strongly typed ids.</summary>
public static class TypedIdConventions
{
    /// <summary>
    /// Stores every <see cref="ITypedId{TSelf, TValue}"/> of <paramref name="assembly"/> as its plain value, so the column is
    /// the one a property of <c>TValue</c> would have. Call it from <c>ConfigureConventions</c>.
    /// </summary>
    public static ModelConfigurationBuilder ConvertTypedIds(this ModelConfigurationBuilder builder, Assembly assembly)
    {
        Check.Null(builder);
        Check.Null(assembly);

        foreach (var type in assembly.GetTypes().Where(type => type is { IsValueType: true, ContainsGenericParameters: false }))
        {
            var contract = type.GetInterfaces().FirstOrDefault(candidate =>
                candidate.IsGenericType
                && candidate.GetGenericTypeDefinition() == typeof(ITypedId<,>)
                && candidate.GenericTypeArguments[0] == type);
            if (contract is not null)
            {
                builder.Properties(type).HaveConversion(typeof(TypedIdConverter<,>).MakeGenericType(contract.GenericTypeArguments));
            }
        }

        return builder;
    }

    private sealed class TypedIdConverter<TSelf, TValue>() : ValueConverter<TSelf, TValue>(id => id.Value, value => Create(value))
        where TSelf : struct, ITypedId<TSelf, TValue>
        where TValue : notnull
    {
        // An expression tree cannot call a static abstract member itself.
        private static TSelf Create(TValue value) => TSelf.From(value);
    }
}
