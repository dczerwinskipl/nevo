using System.Collections;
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
    private static readonly DefaultJsonTypeInfoResolver BaseResolver = new()
    {
        Modifiers = { SortAndValidateObjectType }
    };

    private static readonly JsonSerializerOptions JsonOptions = CreateOptions();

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
        var typeInfo = BaseResolver.GetTypeInfo(type, JsonOptions);

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("$type", type.FullName ?? type.Name);
            writer.WritePropertyName("properties");
            writer.WriteStartObject();

            foreach (var property in typeInfo.Properties)
            {
                if (string.Equals(property.Name, nameof(IMessage.Id), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(property.Name, nameof(IMessage.CreatedAt), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (property.Get is null)
                {
                    continue;
                }

                writer.WritePropertyName(property.Name);
                var value = property.Get(message);
                JsonSerializer.Serialize(writer, value, property.PropertyType, JsonOptions);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        var hash = SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        return Convert.ToHexStringLower(hash);
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            IncludeFields = true,
            TypeInfoResolver = BaseResolver
        };
        options.Converters.Add(new BigIntegerConverter());
        options.Converters.Add(new RuntimeTypeConverterFactory());
        return options;
    }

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
    /// Preserves the runtime type and derived members for abstract, interface, object, and non-sealed base-class
    /// values while letting System.Text.Json handle its own JSON DOM types, collections, converters, and sealed types natively.
    /// </summary>
    private sealed class RuntimeTypeConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) =>
            !typeToConvert.IsSealed
            && !typeToConvert.IsValueType
            && typeToConvert != typeof(string)
            && !typeof(JsonNode).IsAssignableFrom(typeToConvert)
            && !typeof(IEnumerable).IsAssignableFrom(typeToConvert)
            && typeToConvert.GetCustomAttribute<JsonConverterAttribute>() is null;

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
                    var typeInfo = BaseResolver.GetTypeInfo(runtimeType, options);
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
