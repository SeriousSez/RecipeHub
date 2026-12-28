using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RecipeHub.Api.Security;
using RecipeHub.Api.Services;
using RecipeHub.Domain.Entities;
using RecipeHub.Infrastructure;
using System;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace RecipeHub.Api.Controllers;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record StudioEdit([property: JsonRequired] Guid Version, SiteDocument Document);
public record StudioImage(string Photo);

[ApiController, Route("sites")]
[Authorize(AuthenticationSchemes = "Bearer")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(262144)]
public sealed class SitesController(RecipeHubContext db, SiteReader reader) : ControllerBase
{
    private string Owner => User.AccountId();
    private IQueryable<ProfilePhoto> Photos => db.ProfilePhotos.Where(p => p.OwnerId == Owner);
    private IQueryable<ProfileSite> Mine => db.ProfileSites.Where(s => s.OwnerId == Owner);

    [HttpGet("draft")]
    public async Task<IActionResult> Draft(string language = "English")
    {
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == Owner);
        var site = await Mine.AsNoTracking().SingleOrDefaultAsync();
        var document = site == null ? await reader.Initial(user, language == "Danish") : SiteDocument.Read(site.Draft);
        var visible = !await db.PublicProfiles.AnyAsync(p => p.UserId == Owner && !p.IsPublic);
        return Ok(new { owner = user.UserName, version = site?.Version ?? Guid.Empty, document, visible,
            publishedVersion = site?.PublishedVersion, previousVersion = site?.PreviousVersion,
            published = site?.Published != null, previous = site?.Previous != null });
    }

    [HttpPost("preview")]
    public async Task<IActionResult> Preview(SiteDocument document, string language = "English")
    {
        if (!await Valid(document, false)) return BadRequest(new { code = "invalid" });
        var name = await db.Users.Where(u => u.Id == Owner).Select(u => u.UserName).SingleAsync();
        return Ok(await reader.Resolve(Owner, name, document, language));
    }

    [HttpPut("draft")]
    public Task<IActionResult> Save(StudioEdit input) => Store(input, false);

    [HttpPost("publish")]
    public Task<IActionResult> Publish(StudioEdit input) => Store(input, true);

    [HttpPost("restore/{revision}")]
    public Task<IActionResult> Restore(string revision, [FromQuery] Guid version) =>
        Store(new StudioEdit(version, null), false, revision);

    private async Task<bool> Valid(SiteDocument document, bool publish)
    {
        if (document?.Valid(publish) != true) return false;
        var ids = document.Photos();
        return ids.Length == 0 || await Photos.CountAsync(p => ids.Contains(p.Id)) == ids.Length;
    }

    private Task<IActionResult> Store(StudioEdit input, bool publish, string restore = null) => Write(async () =>
    {
        var site = await Mine.SingleOrDefaultAsync();
        if (input.Version != (site?.Version ?? Guid.Empty)) return Conflict(new { code = "stale" });
        var document = input.Document;
        if (restore != null)
        {
            var json = restore switch { "published" => site?.Published, "previous" => site?.Previous, _ => null };
            if (json == null) return NotFound();
            document = SiteDocument.Read(json);
        }
        if (!await Valid(document, publish)) return BadRequest(new { code = "invalid" });
        if (site == null)
        {
            site = new ProfileSite { OwnerId = Owner };
            db.ProfileSites.Add(site);
        }
        site.Version = Guid.NewGuid();
        site.Draft = document.Write();
        if (publish && site.Published != site.Draft)
        {
            site.PreviousVersion = site.PublishedVersion;
            site.PublishedVersion = Guid.NewGuid();
            site.Previous = site.Published;
            site.Published = site.Draft;
        }
        return Ok(new { site.Version, site.PublishedVersion, site.PreviousVersion, document, published = site.Published != null, previous = site.Previous != null });
    });

    [HttpPost("photos"), RequestSizeLimit(4_300_000)]
    public Task<IActionResult> Upload(StudioImage input)
    {
        if (input.Photo == null || !CollectionCover.TryNormalize(input.Photo, out var jpeg))
            return Task.FromResult<IActionResult>(BadRequest(new { code = "image" }));
        return Write(async () =>
        {
            var site = await Mine.AsNoTracking().SingleOrDefaultAsync();
            var retained = new[] { site?.Draft, site?.Published, site?.Previous }.Where(s => s != null)
                .SelectMany(s => SiteDocument.Read(s).Photos()).ToHashSet();
            // Keep recently removed photos for undo, including uploads before the first autosave.
            var rows = await Photos.AsNoTracking().Select(p => new { p.Id, p.CreatedUtc, Bytes = p.Jpeg.Length }).ToListAsync();
            var cutoff = DateTime.UtcNow.AddDays(-1);
            foreach (var old in rows.Where(p => p.CreatedUtc < cutoff && !retained.Contains(p.Id)).ToList())
            {
                db.ProfilePhotos.Remove(new ProfilePhoto { Id = old.Id, OwnerId = Owner });
                rows.Remove(old);
            }
            if (rows.Count >= 128 || rows.Sum(r => (long)r.Bytes) + jpeg.Length > 64L * 1024 * 1024)
                return BadRequest(new { code = "limit" });
            var photo = new ProfilePhoto { Id = Guid.NewGuid(), OwnerId = Owner, Jpeg = jpeg, CreatedUtc = DateTime.UtcNow };
            db.ProfilePhotos.Add(photo);
            return Ok(new { photo.Id });
        });
    }

    [HttpGet("photos/{id:guid}")]
    public async Task<IActionResult> PrivatePhoto(Guid id) =>
        Jpeg(await Photos.Where(p => p.Id == id).Select(p => p.Jpeg).SingleOrDefaultAsync());

    [AllowAnonymous, HttpGet("public/{username}")]
    public async Task<IActionResult> Published(string username, string language = "English")
    {
        var owner = await reader.Visible(username).Select(u => new { u.Id, u.UserName,
            Json = db.ProfileSites.Where(s => s.OwnerId == u.Id).Select(s => s.Published).FirstOrDefault() }).SingleOrDefaultAsync();
        if (owner == null) return NotFound();
        if (owner.Json == null) return NoContent();
        var document = SiteDocument.Read(owner.Json);
        if (!document.Valid(true)) return NotFound();
        return Ok(await reader.Resolve(owner.Id, owner.UserName, document, language));
    }

    [AllowAnonymous, HttpGet("public/{username}/photos/{id:guid}")]
    public async Task<IActionResult> PublicPhoto(string username, Guid id)
    {
        var users = reader.Visible(username);
        var sites = db.ProfileSites.Where(s => users.Any(u => u.Id == s.OwnerId));
        var site = await sites.Select(s => new { s.OwnerId, s.PublishedVersion, s.Published }).SingleOrDefaultAsync();
        if (site?.Published == null || !SiteDocument.Read(site.Published).Blocks.Any(b => !b.Hidden && b.PhotoId == id))
            return NotFound();
        return Jpeg(await db.ProfilePhotos.Where(p => p.Id == id && p.OwnerId == site.OwnerId &&
            sites.Any(s => s.OwnerId == p.OwnerId && s.PublishedVersion == site.PublishedVersion)).Select(p => p.Jpeg).SingleOrDefaultAsync());
    }

    [AllowAnonymous, HttpGet("public/{username}/books/{id:guid}")]
    public async Task<IActionResult> BookCover(string username, Guid id)
    {
        var users = reader.Visible(username);
        return Jpeg(await db.RecipeCollections.Where(c => c.Id == id && c.Visibility == "public" &&
            users.Any(u => u.Id == c.OwnerId)).Select(c => c.Cover).SingleOrDefaultAsync());
    }

    private IActionResult Jpeg(byte[] bytes)
    {
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return bytes == null ? NotFound() : File(bytes, "image/jpeg");
    }

    private async Task<IActionResult> Write(Func<Task<IActionResult>> change)
    {
        if (Owner == null) return Unauthorized();
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync() : null;
        if (tx != null && !await db.LockOwnerAsync(Owner)) return Unauthorized();
        var result = await change();
        if (result is not OkObjectResult) return result;
        try
        {
            await db.SaveChangesAsync();
            if (tx != null) await tx.CommitAsync();
            return result;
        }
        catch (DbUpdateConcurrencyException) { return Conflict(new { code = "stale" }); }
        catch (DbUpdateException e) when (e.InnerException is MySqlConnector.MySqlException { Number: 1062 })
        { return Conflict(new { code = "stale" }); }
    }
}
