using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;

namespace RecipeHub.ApplicationService.Auth;

// One immutable configuration for issuance and validation. Rotation is coordinated
// at process restart. Never read a key, path or algorithm from the token itself.
public sealed class JwtKeyRing
{
    private readonly SymmetricSecurityKey active;
    private readonly SymmetricSecurityKey retiring;
    private readonly DateTimeOffset retireAt;

    public string Issuer { get; }
    public string Audience { get; }
    public int LifetimeMinutes { get; }
    public SigningCredentials Credentials => new(active, SecurityAlgorithms.HmacSha256);

    public JwtKeyRing(IConfiguration configuration)
    {
        var settings = configuration.GetSection("JWTSettings");
        Issuer = Required(settings, "validIssuer");
        Audience = Required(settings, "validAudience");
        if (!int.TryParse(settings["expiryInMinutes"], out var minutes) || minutes is < 1 or > 1440)
            throw new InvalidOperationException("JWTSettings:expiryInMinutes must be between 1 and 1440.");
        LifetimeMinutes = minutes;
        active = ReadKey(Required(settings, "SigningKeyBase64"));

        var previous = settings["PreviousSigningKeyBase64"];
        var until = settings["PreviousValidUntilUtc"];
        if (string.IsNullOrEmpty(previous) && string.IsNullOrEmpty(until)) return;
        retiring = ReadKey(previous);
        if (retiring.KeyId == active.KeyId ||
            !DateTimeOffset.TryParseExact(until, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out retireAt) || retireAt > DateTimeOffset.UtcNow.AddDays(30))
            throw new InvalidOperationException("Use a distinct previous JWT key and a UTC retirement deadline within 30 days.");
    }

    private static string Required(IConfiguration section, string name) =>
        !string.IsNullOrWhiteSpace(section[name]) ? section[name] :
            throw new InvalidOperationException($"Missing JWTSettings:{name}.");

    private static SymmetricSecurityKey ReadKey(string encoded)
    {
        var bytes = new byte[32];
        if (encoded == null || !Convert.TryFromBase64String(encoded, bytes, out var length) ||
            length != bytes.Length || Convert.ToBase64String(bytes) != encoded ||
            bytes.AsSpan().IndexOfAnyExcept(bytes[0]) < 0)
            throw new InvalidOperationException("JWT signing keys must encode 32 random bytes in standard Base64.");
        return new SymmetricSecurityKey(bytes) { KeyId = Base64UrlEncoder.Encode(SHA256.HashData(bytes)) };
    }

    public IEnumerable<SecurityKey> Resolve(string keyId)
    {
        if (keyId == active.KeyId) yield return active;
        else if (retiring != null && keyId == retiring.KeyId && DateTimeOffset.UtcNow < retireAt)
            yield return retiring;
    }
}
