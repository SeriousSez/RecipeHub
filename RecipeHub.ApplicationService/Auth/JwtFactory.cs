using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using RecipeHub.Domain.Entities;

namespace RecipeHub.ApplicationService.Auth;

public sealed class JwtFactory(JwtKeyRing keys, UserManager<User> users) : IJwtFactory
{
    public SigningCredentials GetSigningCredentials() => keys.Credentials;

    // Password resets change Identity's security stamp. Do not expose the stamp itself.
    public static string SessionVersion(User user) =>
        Base64UrlEncoder.Encode(SHA256.HashData(Encoding.UTF8.GetBytes(user.SecurityStamp)));

    public async Task<List<Claim>> GetClaims(User user)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new("session_version", SessionVersion(user))
        };
        // The UI uses roles to show navigation. The API reloads them from Identity.
        foreach (var role in await users.GetRolesAsync(user))
            claims.Add(new Claim(ClaimTypes.Role, role));
        return claims;
    }

    public JwtSecurityToken GenerateTokenOptions(SigningCredentials signingCredentials, List<Claim> claims, bool rememberMe = false)
    {
        var now = DateTime.UtcNow;
        return new JwtSecurityToken(keys.Issuer, keys.Audience, claims, now,
            rememberMe ? now.AddDays(30) : now.AddMinutes(keys.LifetimeMinutes), signingCredentials);
    }
}
