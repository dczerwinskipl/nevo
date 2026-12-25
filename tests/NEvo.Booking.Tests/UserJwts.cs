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
}
