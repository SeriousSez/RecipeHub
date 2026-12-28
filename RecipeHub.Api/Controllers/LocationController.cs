using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RecipeHub.Api.Services;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RecipeHub.Api.Controllers;

[ApiController, Microsoft.AspNetCore.Authorization.Authorize(AuthenticationSchemes = "Bearer"), EnableRateLimiting("GroceryOffers")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LocationController(DealRequests reads) : ControllerBase
{
    public record Lookup(string Query, string CountryCode = "DK");

    [HttpPost("grocery/locations"), RequestSizeLimit(2048)]
    public async Task<IActionResult> Find([FromBody] Lookup input, CancellationToken token)
    {
        if (input?.Query?.Trim().Length is not (>= 2 and <= 140) ||
            input.CountryCode is not ("DK" or "SE" or "NO" or "TR" or "EE")) return BadRequest();
        var result = await reads.Get("Photon",
            $"api/?q={Uri.EscapeDataString(input.Query.Trim())}&countrycode={input.CountryCode.ToLowerInvariant()}&limit=5",
            TimeSpan.Zero, token);
        if (result.Status != "ok") return StatusCode(result.Status == "limited" ? 429 : 503);
        return Ok(result.Data.Rows("features").Select(row =>
        {
            var p = row.Field("properties");
            var point = row.Field("geometry").Rows("coordinates").ToArray();
            var label = string.Join(" ", new[] { p.Text("name"), p.Text("street"), p.Text("housenumber"),
                p.Text("postcode"), p.Text("city") }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
            if (point.Length != 2 || !point[0].TryGetDouble(out var longitude) || !point[1].TryGetDouble(out var latitude) ||
                label.Length is 0 or > 200 || p.Text("countrycode") != input.CountryCode) return null;
            return new { label, latitude, longitude };
        }).Where(x => x != null).ToArray());
    }
}
