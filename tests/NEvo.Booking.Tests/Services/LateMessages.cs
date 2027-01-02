using System.Text.Json;
using System.Text.Json.Nodes;
using NEvo.Booking.Availability.Contracts;

namespace NEvo.Booking.Tests.Services;

/// <summary>Messages of an earlier try, made from what was sent, so that a test delivers them late.</summary>
internal static class LateMessages
{
    public static Guid ExtractHoldId(string envelopeJson)
    {
        using var envelope = JsonDocument.Parse(envelopeJson);
        using var payload = JsonDocument.Parse(envelope.RootElement.GetProperty("Payload").GetString()!);
        return payload.RootElement.GetProperty("HoldId").GetGuid();
    }

    public static string WithFreshMessageId(string envelopeJson)
    {
        var node = JsonNode.Parse(envelopeJson)!.AsObject();
        node["MessageId"] = Guid.NewGuid().ToString();
        return node.ToJsonString();
    }

    public static string ReleaseHoldEnvelope(Guid holdId) => JsonSerializer.Serialize(new
    {
        MessageId = Guid.NewGuid(),
        MessageType = typeof(ReleaseHold).AssemblyQualifiedName,
        Payload = JsonSerializer.Serialize(new ReleaseHold(holdId)),
        Headers = new Dictionary<string, string>()
    });
}
