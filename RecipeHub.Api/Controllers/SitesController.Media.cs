using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using RecipeHub.Api.Services;
using RecipeHub.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RecipeHub.Api.Controllers;

public record PhotoDetails(string Alt, string Caption);

public sealed partial class SitesController
{
    private static Dictionary<Guid, List<string>> Usage(ProfileSite site)
    {
        var used = new Dictionary<Guid, List<string>>();
        void Record(string json, string source)
        {
            foreach (var id in SiteDocument.Read(json).Photos())
            {
                if (!used.ContainsKey(id)) used[id] = new();
                used[id].Add(source);
            }
        }
        if (site != null) Record(site.Draft, "draft");
        foreach (var p in site.Editions()) Record(p.Json, p.Id == site.PublishedVersion ? "published" : p.Id.ToString());
        return used;
    }

    [HttpGet("photos"), EnableRateLimiting("WebsiteHistory")]
    public async Task<IActionResult> Library()
    {
        var used = Usage(await Mine.AsNoTracking().SingleOrDefaultAsync());
        var rows = await Photos.AsNoTracking().OrderByDescending(p => p.CreatedUtc)
            .Select(p => new { p.Id, p.Alt, p.Caption, Bytes = p.Jpeg.Length }).ToListAsync();
        return Ok(new { bytes = rows.Sum(r => r.Bytes), limit = 64 * 1024 * 1024,
            photos = rows.Select(p => new { p.Id, alt = p.Alt ?? "", caption = p.Caption ?? "",
                p.Bytes, usage = used.GetValueOrDefault(p.Id) ?? new List<string>() }) });
    }

    [HttpPut("photos/{id:guid}")]
    public Task<IActionResult> Describe(Guid id, PhotoDetails details) => Write(async () =>
    {
        if (!SiteDocument.Text(details.Alt, 240) || !SiteDocument.Text(details.Caption, 500)) return BadRequest();
        var photo = await Photos.SingleOrDefaultAsync(p => p.Id == id);
        if (photo == null) return NotFound();
        photo.Alt = details.Alt;
        photo.Caption = details.Caption;
        return Ok(new { id });
    });

    [HttpDelete("photos/{id:guid}"), EnableRateLimiting("WebsiteHistory")]
    public Task<IActionResult> Remove(Guid id) => Write(async () =>
    {
        if (!await Photos.AnyAsync(p => p.Id == id)) return NotFound();
        if (Usage(await Mine.AsNoTracking().SingleOrDefaultAsync()).ContainsKey(id)) return Conflict(new { code = "inUse" });
        db.ProfilePhotos.Remove(new ProfilePhoto { Id = id, OwnerId = Owner });
        return Ok(new { id });
    });
}
