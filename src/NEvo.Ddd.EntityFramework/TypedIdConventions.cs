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

        foreach (var type in assembly.GetTypes())
        {
            if (FindValueType(type) is { } valueType)
            {
                builder.Properties(type).HaveConversion(typeof(TypedIdConverter<,>).MakeGenericType(type, valueType));
            }
        }

        return builder;
    }

    /// <summary>The type of the plain value of a typed id, or null for a type that is none.</summary>
    private static Type? FindValueType(Type type)
    {
        if (type is not { IsValueType: true, ContainsGenericParameters: false })
        {
            return null;
        }

        var contract = type.GetInterfaces().FirstOrDefault(candidate =>
            candidate.IsGenericType
            && candidate.GetGenericTypeDefinition() == typeof(ITypedId<,>)
            && candidate.GenericTypeArguments[0] == type);
        return contract?.GenericTypeArguments[1];
    }

    private sealed class TypedIdConverter<TSelf, TValue>() : ValueConverter<TSelf, TValue>(id => id.Value, value => Create(value))
        where TSelf : struct, ITypedId<TSelf, TValue>
        where TValue : notnull
    {
        // An expression tree cannot call a static abstract member itself.
        private static TSelf Create(TValue value) => TSelf.From(value);
    }
}
