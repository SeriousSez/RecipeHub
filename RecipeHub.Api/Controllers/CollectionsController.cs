using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using RecipeHub.Api.Security;
using RecipeHub.Api.Services;
using RecipeHub.Domain.Entities;
using RecipeHub.Infrastructure;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RecipeHub.Api.Controllers;

public record CollectionEdit(string Title, string Slug, string Description, string Introduction,
    string Visibility, Guid[] RecipeIds, Guid? Version = null, string Cover = null, bool RemoveCover = false);

[ApiController]
[Route("collections")]
[Authorize(AuthenticationSchemes = "Bearer")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(4_300_000)]
public sealed class CollectionsController(RecipeHubContext db, CollectionReader reader, IConfiguration config) : ControllerBase
{
    private int MaxBooks => Math.Clamp(config.GetValue("Collections:PerOwner", 250), 1, 2000);
    private int MaxEntries => Math.Clamp(config.GetValue("Collections:RecipesPerCollection", 500), 1, 2000);
    private IQueryable<RecipeCollection> Mine => db.RecipeCollections.Where(c => c.OwnerId == User.AccountId());

    [HttpGet]
    public async Task<IActionResult> List() =>
        Ok(await reader.Summaries(Mine.OrderByDescending(c => c.ModifiedUtc)).ToListAsync());

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, string language = "English")
    {
        var book = await reader.Read(Mine.Where(c => c.Id == id), language, owner: true);
        return book == null ? NotFound() : Ok(book);
    }

    [HttpGet("{id:guid}/recipe-ids")]
    public async Task<IActionResult> RecipeIds(Guid id)
    {
        var owned = Mine.Where(c => c.Id == id);
        if (!await owned.AnyAsync()) return NotFound();
        return Ok(await reader.OrderedRecipes(owned).Select(r => r.Id).ToListAsync());
    }

    [HttpGet("recipes")]
    public async Task<IActionResult> Recipes(string search = "", string scope = "all", int offset = 0, string language = "English")
    {
        search ??= "";
        if (offset < 0 || search.Length > 100 || scope is not ("all" or "mine" or "others")) return BadRequest();
        var user = User.AccountId();
        var query = reader.Published;
        if (scope == "mine") query = query.Where(r => r.Creator.Id == user);
        if (scope == "others") query = query.Where(r => r.Creator.Id != user);
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(r => r.Title.Contains(search) || r.Creator.UserName.Contains(search));
        return Ok(await reader.Cards(query.OrderBy(r => r.Title).ThenBy(r => r.Id).Skip(offset).Take(24), language));
    }

    [AllowAnonymous, HttpGet("public/{username}")]
    public async Task<IActionResult> PublicList(string username)
    {
        var owner = await db.Users.Where(u => u.UserName == username &&
            !db.PublicProfiles.Any(p => p.UserId == u.Id && !p.IsPublic)).Select(u => u.Id).SingleOrDefaultAsync();
        if (owner == null) return NotFound();
        var books = db.RecipeCollections.Where(c => c.OwnerId == owner && c.Visibility == "public")
            .OrderBy(c => c.FeaturedPosition == null).ThenBy(c => c.FeaturedPosition).ThenByDescending(c => c.ModifiedUtc);
        return Ok(await reader.Summaries(books).ToListAsync());
    }

    [AllowAnonymous, HttpGet("public/{username}/{slug}")]
    public async Task<IActionResult> ByLink(string username, string slug, string language = "English")
    {
        var book = await reader.Read(reader.Link(username, slug), language);
        return book == null ? NotFound() : Ok(book);
    }

    [AllowAnonymous, HttpGet("public/{username}/{slug}/cover")]
    public async Task<IActionResult> Cover(string username, string slug)
    {
        var image = await reader.Link(username, slug).Select(c => c.Cover).SingleOrDefaultAsync();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return image == null ? NotFound() : File(image, "image/jpeg");
    }

    [HttpPost, EnableRateLimiting("WebsiteImage")]
    public Task<IActionResult> Create(CollectionEdit edit) => Save(null, edit);

    [HttpPut("{id:guid}"), EnableRateLimiting("WebsiteImage")]
    public Task<IActionResult> Update(Guid id, CollectionEdit edit) => Save(id, edit);

    private Task<IActionResult> Save(Guid? id, CollectionEdit edit) => Write(async () =>
    {
        // Include hidden links for replacement and quota accounting only.
        // Every submitted ID is independently checked against Published below.
        var existing = id.HasValue ? await Mine.IgnoreQueryFilters().Include(c => c.Entries).SingleOrDefaultAsync(c => c.Id == id) : null;
        if (id.HasValue && existing == null) return NotFound();
        if (existing != null && existing.Version != edit.Version) return Conflict(new { code = "stale" });
        var ids = edit.RecipeIds ?? Array.Empty<Guid>();
        var title = edit.Title?.Trim();
        var slug = edit.Slug?.Trim().ToLowerInvariant();
        var description = edit.Description?.Trim() ?? "";
        var intro = edit.Introduction?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(title) || title.Length > 100 || description.Length > 400 || intro.Length > 3000 ||
            new[] { title, description, intro }.Any(t => t.Any(ch => ch is '<' or '>' || (char.IsControl(ch) && ch is not ('\n' or '\r' or '\t')))) ||
            edit.Visibility is not ("public" or "unlisted" or "private") || ids.Distinct().Count() != ids.Length)
            return BadRequest(new { code = "invalid" });
        if (string.IsNullOrEmpty(slug) || slug.Length > 80 || !Regex.IsMatch(slug, "^[a-z0-9]+(-[a-z0-9]+)*$"))
            return BadRequest(new { code = "slug" });
        if (ids.Length > MaxEntries || (existing == null && await Mine.CountAsync() >= MaxBooks))
            return BadRequest(new { code = "limit" });
        if (await Mine.AnyAsync(c => c.Slug == slug && (!id.HasValue || c.Id != id)))
            return Conflict(new { code = "collision" });
        if (ids.Length > 0 && await reader.Published.CountAsync(r => ids.Contains(r.Id)) != ids.Length)
            return BadRequest(new { code = "unavailable" });

        var book = existing ?? new RecipeCollection { Id = Guid.NewGuid(), OwnerId = User.AccountId(), CreatedUtc = DateTime.UtcNow };
        if (edit.Cover != null)
        {
            if (edit.RemoveCover || !CollectionCover.TryNormalize(edit.Cover, out var cover))
                return BadRequest(new { code = "image" });
            var allowance = Math.Clamp(config.GetValue("Collections:CoverStorageMiB", 64), 1, 1024) * 1024L * 1024L;
            var used = await Mine.Where(c => c.Id != book.Id && c.Cover != null).SumAsync(c => (long)c.Cover.Length);
            if (used + cover.Length > allowance) return BadRequest(new { code = "limit" });
            book.Cover = cover;
        }
        else if (edit.RemoveCover) book.Cover = null;
        book.Title = title;
        book.Description = description;
        book.Slug = slug;
        book.Introduction = intro;
        book.Visibility = edit.Visibility;
        if (book.Visibility != "public") book.FeaturedPosition = null;

        var positions = ids.Select((recipeId, index) => (recipeId, index)).ToDictionary(x => x.recipeId, x => x.index);
        foreach (var entry in book.Entries.ToArray())
        {
            if (positions.Remove(entry.RecipeId, out var index)) entry.Position = index;
            else db.CollectionRecipes.Remove(entry);
        }
        foreach (var (recipeId, index) in positions)
            book.Entries.Add(new CollectionRecipe { RecipeId = recipeId, Position = index });
        if (existing == null) db.RecipeCollections.Add(book);
        Touch(book);
        return Ok(new { book.Id, book.Version });
    });

    [HttpPut("{id:guid}/recipes/{recipeId:guid}")]
    public Task<IActionResult> Append(Guid id, Guid recipeId) => Write(async () =>
    {
        var book = await Mine.IgnoreQueryFilters().Include(c => c.Entries).SingleOrDefaultAsync(c => c.Id == id);
        if (book == null || !await reader.Published.AnyAsync(r => r.Id == recipeId)) return NotFound();
        if (book.Entries.Any(e => e.RecipeId == recipeId)) return NoContent();
        if (book.Entries.Count >= MaxEntries) return BadRequest(new { code = "limit" });
        var next = book.Entries.Select(e => e.Position).DefaultIfEmpty(-1).Max() + 1;
        book.Entries.Add(new CollectionRecipe { RecipeId = recipeId, Position = next });
        Touch(book);
        return NoContent();
    });

    [HttpPut("featured")]
    public Task<IActionResult> Feature([FromBody] Guid[] ids) => Write(async () =>
    {
        if (ids.Length > MaxBooks || ids.Distinct().Count() != ids.Length) return BadRequest();
        var rows = await Mine.Where(c => c.Visibility == "public")
            .Select(c => new { c.Id, c.FeaturedPosition, c.Version }).ToListAsync();
        if (ids.Except(rows.Select(r => r.Id)).Any()) return BadRequest();
        foreach (var row in rows)
        {
            var index = Array.IndexOf(ids, row.Id);
            int? position = index < 0 ? null : index;
            if (position == row.FeaturedPosition) continue;
            var stub = new RecipeCollection { Id = row.Id, Version = row.Version };
            db.Attach(stub);
            stub.FeaturedPosition = position;
            db.Entry(stub).Property(c => c.FeaturedPosition).IsModified = true;
            Touch(stub);
        }
        return NoContent();
    });

    [HttpDelete("{id:guid}")]
    public Task<IActionResult> Delete(Guid id, [FromQuery] Guid version) => Write(async () =>
    {
        var book = await Mine.SingleOrDefaultAsync(c => c.Id == id);
        if (book == null) return NotFound();
        if (book.Version != version) return Conflict(new { code = "stale" });
        db.Remove(book);
        return NoContent();
    });

    private static void Touch(RecipeCollection book)
    {
        book.ModifiedUtc = DateTime.UtcNow;
        book.Version = Guid.NewGuid();
    }

    private async Task<IActionResult> Write(Func<Task<IActionResult>> action)
    {
        var owner = User.AccountId();
        if (owner == null) return Unauthorized();
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync() : null;
        if (tx != null && !await db.LockOwnerAsync(owner)) return Unauthorized();
        var response = await action();
        if (response is not (OkObjectResult or NoContentResult)) return response;
        try
        {
            await db.SaveChangesAsync();
            if (tx != null) await tx.CommitAsync();
            return response;
        }
        catch (DbUpdateConcurrencyException) { return Conflict(new { code = "stale" }); }
        catch (DbUpdateException ex) when (ex.InnerException is MySqlConnector.MySqlException { Number: 1062 or 1452 })
        {
            return Conflict(new { code = "stale" });
        }
    }
}
