using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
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
[RequestSizeLimit(786432)]
public sealed partial class SitesController(RecipeHubContext db, SiteReader reader) : ControllerBase
{
    private string Owner => User.AccountId();
    private IQueryable<ProfilePhoto> Photos => db.ProfilePhotos.Where(p => p.OwnerId == Owner);
    private IQueryable<ProfileSite> Mine => db.ProfileSites.Where(s => s.OwnerId == Owner);

    [HttpGet("draft"), EnableRateLimiting("WebsiteHistory")]
    public async Task<IActionResult> Draft(string language = "English")
    {
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == Owner);
        var site = await Mine.AsNoTracking().SingleOrDefaultAsync();
        var document = site == null ? await reader.Initial(user, language == "Danish") : SiteDocument.Read(site.Draft);
        var visible = !await db.PublicProfiles.AnyAsync(p => p.UserId == Owner && !p.IsPublic);
        return Ok(new { owner = user.UserName, version = site?.Version ?? Guid.Empty, document, visible,
            history = site.History(), publishedVersion = site?.PublishedVersion, previousVersion = site?.PreviousVersion,
            published = site?.Published != null, previous = site?.Previous != null });
    }

    [HttpPost("preview")]
    public async Task<IActionResult> Preview(SiteDocument document, string language = "English", Guid? pageId = null)
    {
        if (!await Valid(document, false)) return BadRequest(new { code = "invalid" });
        if (pageId.HasValue && !document.AllPages().Any(p => p.Id == pageId)) return NotFound();
        var name = await db.Users.Where(u => u.Id == Owner).Select(u => u.UserName).SingleAsync();
        return Ok(await reader.Resolve(Owner, name, document, language, pageId, true));
    }

    [HttpGet("history/{id:guid}"), EnableRateLimiting("WebsiteHistory")]
    public async Task<IActionResult> Revision(Guid id)
    {
        var site = await Mine.AsNoTracking().SingleOrDefaultAsync();
        var json = site.Revision(id.ToString());
        return json == null ? NotFound() : Ok(SiteDocument.Read(json));
    }

    [HttpPut("draft"), EnableRateLimiting("WebsiteHistory")]
    public Task<IActionResult> Save(StudioEdit input) => Store(input, false);

    [HttpPost("publish"), EnableRateLimiting("WebsiteHistory")]
    public Task<IActionResult> Publish(StudioEdit input) => Store(input, true);

    [HttpPost("unpublish"), EnableRateLimiting("WebsiteHistory")]
    public Task<IActionResult> Unpublish([FromQuery] Guid version) => Write(async () =>
    {
        var site = await Mine.SingleOrDefaultAsync();
        if (site?.Published == null) return NotFound();
        if (site.Version != version) return Conflict(new { code = "stale" });
        site.Unpublish();
        site.Version = Guid.NewGuid();
        return RevisionResult(site, SiteDocument.Read(site.Draft));
    });

    [HttpPost("restore/{revision}"), EnableRateLimiting("WebsiteHistory")]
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
            var json = site.Revision(restore);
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
        if (publish) site.Publish(document);
        return RevisionResult(site, document);
    });

    private OkObjectResult RevisionResult(ProfileSite site, SiteDocument document) =>
        Ok(new { history = site.History(), site.Version, site.PublishedVersion, site.PreviousVersion, document,
            published = site.Published != null, previous = site.Previous != null });

    [HttpPost("photos"), RequestSizeLimit(4_300_000), EnableRateLimiting("WebsiteImage")]
    public Task<IActionResult> Upload(StudioImage input)
    {
        if (input.Photo == null || !CollectionCover.TryNormalize(input.Photo, out var jpeg))
            return Task.FromResult<IActionResult>(BadRequest(new { code = "image" }));
        return Write(async () =>
        {
            var rows = await Photos.AsNoTracking().Select(p => new { Bytes = p.Jpeg.Length }).ToListAsync();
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
    public async Task<IActionResult> Published(string username, string language = "English", string slug = "")
    {
        var owner = await reader.Visible(username).Select(u => new { u.Id, u.UserName,
            Site = db.ProfileSites.Where(s => s.OwnerId == u.Id).Select(s => new { s.Published, s.Redirects }).FirstOrDefault() }).SingleOrDefaultAsync();
        if (owner == null) return NotFound();
        if (owner.Site?.Published == null) return string.IsNullOrEmpty(slug) ? NoContent() : NotFound();
        var document = SiteDocument.Read(owner.Site.Published);
        if (!document.Valid(true)) return NotFound();
        var page = SiteHistory.Find(document, slug, owner.Site.Redirects);
        if (page == null) return NotFound();
        return Ok(await reader.Resolve(owner.Id, owner.UserName, document, language, page.Id));
    }

    [AllowAnonymous, HttpGet("public/{username}/photos/{id:guid}")]
    public async Task<IActionResult> PublicPhoto(string username, Guid id)
    {
        var users = reader.Visible(username);
        var sites = db.ProfileSites.Where(s => users.Any(u => u.Id == s.OwnerId));
        var site = await sites.Select(s => new { s.OwnerId, s.PublishedVersion, s.Published }).SingleOrDefaultAsync();
        if (site?.Published == null || !SiteDocument.Read(site.Published).Photos(true).Contains(id))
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
