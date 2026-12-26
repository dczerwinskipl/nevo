using System.Reflection;
using LanguageExt;

namespace NEvo.Messaging.Web;

/// <summary>
/// <c>Option</c> and <c>Either</c> do not survive JSON: the caller in another host would get other values than in process,
/// without an error.
/// </summary>
internal static class QueryResults
{
    public static void EnsureCanTravel(Type queryType, Type resultType)
    {
        // The result, and what it holds as a list or dictionary.
        var types = new List<Type> { Unwrap(resultType) };
        if (!IsOptionOrEither(types[0]))
        {
            types.AddRange(ElementTypes(types[0]));
        }

        foreach (var type in types)
        {
            if (IsOptionOrEither(type))
            {
                throw Refused(queryType, resultType, $"{Name(type)} is in it");
            }

            var property = Properties(type).FirstOrDefault(p => IsOptionOrEither(Unwrap(p.PropertyType)));
            if (property is not null)
            {
                throw Refused(queryType, resultType, $"property {Name(type)}.{property.Name} is {Name(property.PropertyType)}");
            }
        }
    }

    private static InvalidOperationException Refused(Type queryType, Type resultType, string reason)
        => new($"AcceptQuery<{Name(queryType)}, {Name(resultType)}>: the result cannot travel between hosts, {reason}. " +
               "Option and Either are not supported there; return a plain record or list.");

    private static Type Unwrap(Type type) => Nullable.GetUnderlyingType(type) ?? type;

    private static bool IsOptionOrEither(Type type)
        => type.IsGenericType
           && (type.GetGenericTypeDefinition() == typeof(Option<>) || type.GetGenericTypeDefinition() == typeof(Either<,>));

    private static IEnumerable<Type> ElementTypes(Type type)
    {
        var elements = type.GetInterfaces().Append(type)
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            .Select(i => Unwrap(i.GetGenericArguments()[0]));

        // A dictionary holds keys and values.
        return elements.SelectMany(element => element.IsGenericType && element.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)
            ? element.GetGenericArguments().Select(Unwrap)
            : [element]);
    }

    // An interface does not list the properties of the interfaces it derives from.
    private static IEnumerable<PropertyInfo> Properties(Type type)
        => (type.IsInterface ? type.GetInterfaces().Append(type) : [type])
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Where(p => p.GetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0);

    private static string Name(Type type)
        => type.IsGenericType
            ? $"{type.Name[..type.Name.IndexOf('`')]}<{string.Join(", ", type.GetGenericArguments().Select(Name))}>"
            : type.Name;
}
