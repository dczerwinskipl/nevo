using LanguageExt;
using System.Text.Json;
using NEvo.Messaging.Context;

namespace NEvo.Messaging.EntityFramework;

/// <summary>The headers as an outbox row stores them: JSON, without reserved keys on the way in and out.</summary>
internal static class OutboxHeaders
{
    public static string Serialize(MessageContextHeaders? headers) =>
        JsonSerializer.Serialize<IDictionary<string, string>>(ReservedHeaders.Strip(headers ?? new MessageContextHeaders()).Headers);

    public static Either<Exception, MessageContextHeaders> Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new MessageContextHeaders();
        }

        try
        {
            var dictionary = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            return dictionary is null
                ? new InvalidOperationException("Outbox message headers are not a JSON object.")
                : ReservedHeaders.Strip(dictionary).Headers;
        }
        catch (JsonException ex)
        {
            return new InvalidOperationException("Outbox message headers are malformed.", ex);
        }
    }
}
