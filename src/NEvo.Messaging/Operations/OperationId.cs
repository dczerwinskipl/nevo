using LanguageExt;

namespace NEvo.Messaging.Operations;

internal static class OperationId
{
    public const string MalformedCode = "operation.malformed";
    public static readonly TimeSpan MaxFutureSkew = TimeSpan.FromDays(1);

    private static readonly long MaxDateTimeOffsetUnixMs = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();

    public static Either<Exception, DateTimeOffset> Validate(Guid operationId, DateTimeOffset now)
    {
        if (!TryExtractTimestamp(operationId, out var timestamp))
        {
            return new MalformedMessageException(MalformedCode, "OperationId must be a valid UUID version 7.");
        }

        if (timestamp > now + MaxFutureSkew)
        {
            return new MalformedMessageException(MalformedCode, "OperationId timestamp cannot be more than one day in the future.");
        }

        return timestamp;
    }

    public static bool TryExtractTimestamp(Guid operationId, out DateTimeOffset timestamp)
    {
        timestamp = default;

        if (operationId.Version != 7 || (operationId.Variant & 0xC) != 0x8)
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[16];
        if (!operationId.TryWriteBytes(bytes, bigEndian: true, out _))
        {
            return false;
        }

        var unixMs = ((long)bytes[0] << 40)
            | ((long)bytes[1] << 32)
            | ((long)bytes[2] << 24)
            | ((long)bytes[3] << 16)
            | ((long)bytes[4] << 8)
            | bytes[5];

        if (unixMs < 0 || unixMs > MaxDateTimeOffsetUnixMs)
        {
            return false;
        }

        timestamp = DateTimeOffset.FromUnixTimeMilliseconds(unixMs);
        return true;
    }
}
