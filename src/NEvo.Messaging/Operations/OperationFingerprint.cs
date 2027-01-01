using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace NEvo.Messaging.Operations;

internal static class OperationFingerprint
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { IncludeFields = true };
    private static readonly ConcurrentDictionary<Type, MemberInfo[]> MembersCache = new();

    public static string Compute(IMessage message)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteMessage(writer, message);
        }

        var hash = SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        return Convert.ToHexStringLower(hash);
    }

    private static void WriteMessage(Utf8JsonWriter writer, IMessage message)
    {
        var type = message.GetType();
        var members = MembersCache.GetOrAdd(type, GetMembers);

        writer.WriteStartObject();
        writer.WriteString("$type", type.FullName ?? type.Name);
        writer.WritePropertyName("properties");
        writer.WriteStartObject();

        foreach (var member in members)
        {
            if (string.Equals(member.Name, nameof(IMessage.Id), StringComparison.Ordinal)
                || string.Equals(member.Name, nameof(IMessage.CreatedAt), StringComparison.Ordinal))
            {
                continue;
            }

            writer.WritePropertyName(member.Name);
            WriteValue(writer, GetMemberValue(member, message));
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private static void WriteValue(Utf8JsonWriter writer, object? value)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        var type = value.GetType();
        if (IsScalar(type))
        {
            JsonSerializer.Serialize(writer, value, type, JsonOptions);
            return;
        }

        if (value is IDictionary dictionary)
        {
            writer.WriteStartObject();
            writer.WriteString("$type", type.FullName ?? type.Name);
            writer.WritePropertyName("$entries");
            writer.WriteStartArray();
            var entries = new List<(string SortKey, object Key, object? Val)>();
            foreach (DictionaryEntry entry in dictionary)
            {
                entries.Add((entry.Key.ToString() ?? string.Empty, entry.Key, entry.Value));
            }

            entries.Sort((a, b) => StringComparer.Ordinal.Compare(a.SortKey, b.SortKey));
            foreach (var (_, k, v) in entries)
            {
                writer.WriteStartArray();
                WriteValue(writer, k);
                WriteValue(writer, v);
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            return;
        }

        if (value is IEnumerable enumerable)
        {
            writer.WriteStartArray();
            foreach (var item in enumerable)
            {
                WriteValue(writer, item);
            }

            writer.WriteEndArray();
            return;
        }

        var members = MembersCache.GetOrAdd(type, GetMembers);
        writer.WriteStartObject();
        writer.WriteString("$type", type.FullName ?? type.Name);
        foreach (var member in members)
        {
            writer.WritePropertyName(member.Name);
            WriteValue(writer, GetMemberValue(member, value));
        }

        writer.WriteEndObject();
    }

    private static bool IsScalar(Type type) =>
        type.IsPrimitive
        || type.IsEnum
        || type == typeof(string)
        || type == typeof(decimal)
        || type == typeof(Guid)
        || type == typeof(DateTime)
        || type == typeof(DateTimeOffset)
        || type == typeof(DateOnly)
        || type == typeof(TimeOnly)
        || type == typeof(TimeSpan)
        || type == typeof(Uri)
        || type == typeof(byte[]);

    private static MemberInfo[] GetMembers(Type type)
    {
        var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
            .Cast<MemberInfo>();

        var fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Cast<MemberInfo>();

        return properties.Concat(fields)
            .OrderBy(m => m.Name, StringComparer.Ordinal)
            .ToArray();
    }

    private static object? GetMemberValue(MemberInfo member, object instance) => member switch
    {
        PropertyInfo property => property.GetValue(instance),
        FieldInfo field => field.GetValue(instance),
        _ => throw new InvalidOperationException($"Unsupported member '{member.Name}'.")
    };
}
