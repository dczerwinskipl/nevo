using NEvo.Messaging.Attributes;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;

namespace NEvo.Messaging.Outbox;

/// <summary>The key of an event whose order of delivery has to be kept, from its <see cref="PartitionKeyAttribute"/> property.</summary>
internal static class OrderKey
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Properties = new();

    /// <returns>The value of the property, as <c>Type:value</c> when the attribute has a type; null when the event has no order.</returns>
    /// <exception cref="InvalidOperationException">The event has two or more key properties.</exception>
    public static string? Of(IMessage message)
    {
        var properties = Properties.GetOrAdd(message.GetType(), Find);
        if (properties.Length == 0)
        {
            return null;
        }

        if (properties.Length > 1)
        {
            throw new InvalidOperationException(
                $"Event '{message.GetType().FullName}' has more than one [PartitionKey] property: {string.Join(", ", properties.Select(p => p.Name))}.");
        }

        var value = Format(properties[0].GetValue(message));
        if (value is null)
        {
            return null;
        }

        var type = properties[0].GetCustomAttribute<PartitionKeyAttribute>(true)!.Type;
        return string.IsNullOrEmpty(type) ? value : $"{type}:{value}";
    }

    private static PropertyInfo[] Find(Type messageType) =>
        messageType
            .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(p => Attribute.IsDefined(p, typeof(PartitionKeyAttribute), true))
            .ToArray();

    // The same value has to give the same key in every process, and different moments different keys.
    private static string? Format(object? value) => value switch
    {
        null => null,
        DateTime time => time.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset time => time.ToString("O", CultureInfo.InvariantCulture),
        TimeOnly time => time.ToString("O", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };
}
