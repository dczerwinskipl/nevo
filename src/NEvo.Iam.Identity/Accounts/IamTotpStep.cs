using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace NEvo.Iam.Identity.Accounts;

/// <summary>
/// The time step (RFC 6238) of the last code an account's authenticator was accepted with, kept in Identity's user token store. A
/// code is accepted once: only a code of a later step follows it (RFC 6238 §5.2). The step is stored with a hash of the key it
/// belongs to, so a new key starts without one, whoever changed it.
/// </summary>
internal static class IamTotpStep
{
    /// <summary>The login provider of NEvo's entries in the user token store.</summary>
    private const string Provider = "[NevoIam]";

    private const string LastStep = "TotpLastStep";

    private const int StepSeconds = 30;

    /// <summary>Identity accepts two steps in each direction; one more, because time goes on after its verification.</summary>
    private const int Tolerance = 3;

    /// <summary>
    /// Uses up a code Identity has just verified, unless it, or a later one, was accepted before. The write takes part in the
    /// operation's transaction and changes the account's concurrency stamp: of two operations at once one fails, and a code of an
    /// operation that does not commit stays unused.
    /// </summary>
    public static async Task<IamCodeResult> UseAsync(IamAccountScope scope, IamUser user, string code)
    {
        // Codes of another format than the enrollment's (a host's own authenticator provider) have no step and are not valid.
        if (await scope.Users.GetAuthenticatorKeyAsync(user) is not { } key || Find(key, code) is not { } step)
            return IamCodeResult.Invalid;

        var keyHash = IamAccountOperations.Hash(key);
        var stored = (await scope.Users.GetAuthenticationTokenAsync(user, Provider, LastStep))?.Split('|');
        if (stored is [var usedKey, var used] && usedKey == keyHash && step <= long.Parse(used, CultureInfo.InvariantCulture))
            return IamCodeResult.AlreadyUsed;

        IamAccountScope.Ensure(await scope.Users.SetAuthenticationTokenAsync(user, Provider, LastStep,
            string.Join('|', keyHash, step.ToString(CultureInfo.InvariantCulture))));
        return IamCodeResult.Accepted;
    }

    /// <summary>The latest step around now with this code. Identity reads the system clock for its verification, so this does too.</summary>
    private static long? Find(string base32Key, string code)
    {
        if (!int.TryParse(code, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            return null;

        var key = Decode(base32Key);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / StepSeconds;
        for (var step = now + Tolerance; step >= now - Tolerance; step--)
        {
            if (Compute(key, step) == value)
                return step;
        }

        return null;
    }

    private static int Compute(byte[] key, long step)
    {
        Span<byte> counter = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> hash = stackalloc byte[HMACSHA1.HashSizeInBytes];
#pragma warning disable CA5350 // RFC 6238 with HMAC-SHA-1: what authenticator applications and Identity use.
        HMACSHA1.HashData(key, counter, hash);
#pragma warning restore CA5350
        return (BinaryPrimitives.ReadInt32BigEndian(hash[(hash[^1] & 0x0f)..]) & 0x7fffffff) % 1_000_000;
    }

    /// <summary>Base32 (RFC 4648), the form of Identity's authenticator keys.</summary>
    private static byte[] Decode(string base32)
    {
        var digits = base32.TrimEnd('=').ToUpperInvariant();
        var bytes = new byte[digits.Length * 5 / 8];
        var (buffer, bits, length) = (0, 0, 0);
        foreach (var digit in digits)
        {
            var value = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(digit, StringComparison.Ordinal);
            if (value < 0)
                throw new FormatException("The authenticator key is not base32.");
            buffer = ((buffer & 0xff) << 5) | value;
            bits += 5;
            if (bits < 8)
                continue;
            bits -= 8;
            bytes[length++] = (byte)(buffer >> bits);
        }

        return bytes;
    }
}
