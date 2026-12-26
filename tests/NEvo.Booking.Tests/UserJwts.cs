using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace NEvo.Booking.Tests;

/// <summary>Tokens as <c>dotnet user-jwts</c> issues them, signed with a key of the test.</summary>
internal static class UserJwts
{
    public const string Issuer = "dotnet-user-jwts";

    public static string Sign(byte[] key, string issuer, string sub, string[] roles, string audience, bool unsigned = false)
    {
        var claims = new Dictionary<string, object> { ["sub"] = sub };
        if (roles.Length > 0)
            claims["role"] = roles.Length == 1 ? roles[0] : roles;

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Claims = claims,
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = unsigned ? null : new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256)
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    /// <summary>An unsigned token with <c>"iss": null</c>, which the token library does not write.</summary>
    public static string UnsignedWithANullIssuer(string sub, string audience)
    {
        var expires = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
        return $"{Encode("""{"alg":"none","typ":"JWT"}""")}.{Encode($$"""{"iss":null,"sub":"{{sub}}","aud":"{{audience}}","exp":{{expires}}}""")}.";

        static string Encode(string json) => Base64UrlEncoder.Encode(json);
    }
}
