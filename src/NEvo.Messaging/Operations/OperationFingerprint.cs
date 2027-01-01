using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace NEvo.Messaging.Operations;

internal static class OperationFingerprint
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> PropertiesCache = new();

    public static string Compute(IMessage message)
    {
        var type = message.GetType();
        var properties = PropertiesCache.GetOrAdd(type, GetFingerprintProperties);

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("type", type.FullName ?? type.Name);
            writer.WritePropertyName("properties");
            writer.WriteStartObject();

            foreach (var property in properties)
            {
                writer.WritePropertyName(property.Name);
                JsonSerializer.Serialize(writer, property.GetValue(message), property.PropertyType, JsonOptions);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        var hash = SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        return Convert.ToHexStringLower(hash);
    }

    private static PropertyInfo[] GetFingerprintProperties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead
                && p.GetIndexParameters().Length == 0
                && !string.Equals(p.Name, nameof(IMessage.Id), StringComparison.Ordinal)
                && !string.Equals(p.Name, nameof(IMessage.CreatedAt), StringComparison.Ordinal))
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .ToArray();
}
