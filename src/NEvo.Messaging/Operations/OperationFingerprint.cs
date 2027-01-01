using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using LanguageExt;

namespace NEvo.Messaging.Operations;

internal static class OperationFingerprint
{
    private static readonly DefaultJsonTypeInfoResolver MetadataResolver = new()
    {
        Modifiers = { SortAndValidateObjectType }
    };

    // Options without RuntimeTypeConverterFactory, used to inspect System.Text.Json's own Kind and Properties
    // without triggering RuntimeTypeConverterFactory (which would yield Kind.None and zero properties).
    private static readonly JsonSerializerOptions MetadataOptions = CreateMetadataOptions();

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static readonly ConcurrentDictionary<Type, MemberInfo[]> MessageMembersCache = new();

    public static Either<Exception, string> TryCompute(IMessage message)
    {
        try
        {
            return Compute(message);
        }
        catch (Exception ex) when (ex is NotSupportedException or JsonException)
        {
            return ex;
        }
    }

    public static string Compute(IMessage message)
    {
        var type = message.GetType();
        var members = MessageMembersCache.GetOrAdd(type, GetMessageMembers);

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("$type", type.FullName ?? type.Name);
            writer.WritePropertyName("properties");
            writer.WriteStartObject();

            foreach (var member in members)
            {
                writer.WritePropertyName(member.Name);
                var (value, memberType) = GetMemberValueAndType(member, message);
                JsonSerializer.Serialize(writer, value, memberType, JsonOptions);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        var hash = SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        return Convert.ToHexStringLower(hash);
    }

    private static JsonSerializerOptions CreateMetadataOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            IncludeFields = true,
            TypeInfoResolver = MetadataResolver
        };
        options.Converters.Add(new BigIntegerConverter());
        return options;
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            IncludeFields = true,
            TypeInfoResolver = MetadataResolver
        };
        options.Converters.Add(new BigIntegerConverter());
        options.Converters.Add(new RuntimeTypeConverterFactory());
        return options;
    }

    private static MemberInfo[] GetMessageMembers(Type type)
    {
        var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead
                && p.GetIndexParameters().Length == 0
                && !string.Equals(p.Name, nameof(IMessage.Id), StringComparison.Ordinal)
                && !string.Equals(p.Name, nameof(IMessage.CreatedAt), StringComparison.Ordinal))
            .Cast<MemberInfo>();

        var fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Cast<MemberInfo>();

        return properties.Concat(fields)
            .OrderBy(m => m.Name, StringComparer.Ordinal)
            .ToArray();
    }

    private static (object? Value, Type MemberType) GetMemberValueAndType(MemberInfo member, object instance) => member switch
    {
        PropertyInfo property => (property.GetValue(instance), property.PropertyType),
        FieldInfo field => (field.GetValue(instance), field.FieldType),
        _ => throw new NotSupportedException($"Unsupported member '{member.Name}'.")
    };

    private static void SortAndValidateObjectType(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        if (typeInfo.Properties.Count == 0
            && typeInfo.Type.GetCustomAttribute<JsonConverterAttribute>() is null
            && HasInstanceState(typeInfo.Type))
        {
            throw new NotSupportedException(
                $"Type '{typeInfo.Type.FullName}' cannot be fingerprinted because it has non-public state with no serializable public members or JsonConverter.");
        }

        var sorted = typeInfo.Properties.OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
        typeInfo.Properties.Clear();
        foreach (var prop in sorted)
        {
            typeInfo.Properties.Add(prop);
        }
    }

    private static bool HasInstanceState(Type type)
    {
        for (var current = type; current is not null && current != typeof(object) && current != typeof(ValueType); current = current.BaseType)
        {
            if (current.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Length > 0)
            {
                return true;
            }
        }

        return false;
    }

    private sealed class BigIntegerConverter : JsonConverter<BigInteger>
    {
        public override BigInteger Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => BigInteger.Parse(reader.GetString()!, CultureInfo.InvariantCulture);

        public override void Write(Utf8JsonWriter writer, BigInteger value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToString("R", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Preserves the runtime type and derived members for abstract, interface, object, and non-sealed object types
    /// while letting System.Text.Json handle types with its own converter (Kind != Object, such as Uri, JsonNode,
    /// collections, custom [JsonConverter] types, and scalars) natively.
    /// </summary>
    private sealed class RuntimeTypeConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert)
        {
            if (typeToConvert.IsSealed
                || typeToConvert.IsValueType
                || typeToConvert == typeof(string)
                || typeof(JsonNode).IsAssignableFrom(typeToConvert)
                || typeof(IEnumerable).IsAssignableFrom(typeToConvert)
                || typeToConvert.GetCustomAttribute<JsonConverterAttribute>() is not null)
            {
                return false;
            }

            if (typeToConvert.IsAbstract || typeToConvert.IsInterface || typeToConvert == typeof(object))
            {
                return true;
            }

            // Only intercept non-sealed concrete types that System.Text.Json treats as Objects (not built-in converters like Uri).
            return MetadataOptions.GetTypeInfo(typeToConvert).Kind == JsonTypeInfoKind.Object;
        }

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(RuntimeTypeConverter<>).MakeGenericType(typeToConvert))!;

        private sealed class RuntimeTypeConverter<TDeclared> : JsonConverter<TDeclared>
        {
            public override TDeclared Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
                => throw new NotSupportedException("OperationFingerprint only serializes values.");

            public override void Write(Utf8JsonWriter writer, TDeclared value, JsonSerializerOptions options)
            {
                if (value is null)
                {
                    writer.WriteNullValue();
                    return;
                }

                var runtimeType = value.GetType();
                writer.WriteStartObject();
                writer.WriteString("$type", runtimeType.FullName ?? runtimeType.Name);

                if (runtimeType != typeof(TDeclared))
                {
                    writer.WritePropertyName("$value");
                    JsonSerializer.Serialize(writer, value, runtimeType, options);
                }
                else
                {
                    var typeInfo = MetadataOptions.GetTypeInfo(runtimeType);
                    foreach (var prop in typeInfo.Properties)
                    {
                        if (prop.Get is null)
                        {
                            continue;
                        }

                        writer.WritePropertyName(prop.Name);
                        JsonSerializer.Serialize(writer, prop.Get(value), prop.PropertyType, options);
                    }
                }

                writer.WriteEndObject();
            }
        }
    }
}
