using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;

namespace RecipeHub.TranslationTests;

internal static class TestJwt
{
    internal static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    internal static void Configure(IConfigurationBuilder builder, string key = null, string previous = null, string until = null)
    {
        builder.AddInMemoryCollection(new Dictionary<string, string>
        {
            ["JWTSettings:SigningKeyBase64"] = key ?? NewKey(),
            ["JWTSettings:PreviousSigningKeyBase64"] = previous,
            ["JWTSettings:PreviousValidUntilUtc"] = until,
            ["JWTSettings:validIssuer"] = "isolated",
            ["JWTSettings:validAudience"] = "local",
            ["JWTSettings:expiryInMinutes"] = "5"
        });
    }
}
