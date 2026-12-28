using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using RecipeHub.ApplicationService.Auth;
using RecipeHub.Domain.Entities;
using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Threading.Tasks;

namespace RecipeHub.Api.Security;

public static class BearerIdentity
{
    public static string AccountId(this ClaimsPrincipal principal) =>
        principal.FindFirstValue(ClaimTypes.NameIdentifier);

    public static bool Owns(this ClaimsPrincipal principal, Guid id) =>
        id != Guid.Empty && Guid.TryParse(principal.AccountId(), out var account) && account == id;

    public static async Task ValidateAsync(TokenValidatedContext context)
    {
        var principal = context.Principal;
        var subject = principal.FindFirstValue(JwtRegisteredClaimNames.Sub);
        var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<User>>();
        var account = Guid.TryParse(subject, out _) ? await users.FindByIdAsync(subject) : null;
        if (account == null || !account.EmailConfirmed || string.IsNullOrEmpty(account.SecurityStamp) ||
            principal.FindFirstValue("session_version") != JwtFactory.SessionVersion(account) ||
            await users.IsLockedOutAsync(account))
        {
            context.Fail("Session is no longer valid.");
            return;
        }

        // Rebuild the principal from the current account, including role removals and renames.
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, account.Id),
            new(ClaimTypes.Name, account.UserName)
        };
        foreach (var role in await users.GetRolesAsync(account))
            claims.Add(new Claim(ClaimTypes.Role, role));

        context.Principal = new ClaimsPrincipal(new ClaimsIdentity(claims, JwtBearerDefaults.AuthenticationScheme));
    }
}
