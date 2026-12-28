using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using RecipeHub.Api.Services;
using RecipeHub.Domain.Models;
using RecipeHub.Infrastructure;
using System;
using RecipeHub.Api.Security;
using System.Threading.Tasks;
using System.Linq;
using System.Text.Json;
using RecipeHub.Domain.Entities.Grocery;

namespace RecipeHub.Api.Controllers;

[ApiController, Authorize(AuthenticationSchemes = "Bearer")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(2_000_000)]
public sealed class ShoppingController(RecipeHubContext db, IConfiguration config) : ControllerBase
{
    public sealed record Preferences(string Label, double? Latitude, double? Longitude, double RadiusKm,
        string[] PreferredChains, string[] ExcludedChains, string[] Memberships,
        decimal? VisitCost = null, decimal? MinimumSavings = null);

    [HttpGet("grocery/preferences")]
    public Task<IActionResult> PreferencesForOwner() => ForOwner(async owner =>
    {
        var saved = await db.ShoppingPreferences.FindAsync(owner);
        if (saved == null) return NoContent();
        return Ok(JsonSerializer.Deserialize<Preferences>(saved.Document));
    });

    [HttpPut("grocery/preferences")]
    public Task<IActionResult> SavePreferences([FromBody] Preferences data) => ForOwner(async owner =>
    {
        if (data == null || string.IsNullOrWhiteSpace(data.Label) || data.Label.Length > 200 ||
            data.Latitude is not (>= -90 and <= 90) || data.Longitude is not (>= -180 and <= 180) ||
            data.VisitCost is < 0 or > 10000 || data.MinimumSavings is < 0 or > 10000 ||
            data.RadiusKm is not (>= 1 and <= 50) ||
            new[] { data.PreferredChains, data.ExcludedChains, data.Memberships }.Any(list =>
                list == null || list.Length > 30 || list.Any(c => string.IsNullOrWhiteSpace(c) || c.Length > 60)) ||
            data.PreferredChains.Select(DealMatch.Chain).Intersect(data.ExcludedChains.Select(DealMatch.Chain)).Any())
            return BadRequest(new { code = "invalid_preferences" });
        var saved = await db.ShoppingPreferences.FindAsync(owner);
        if (saved == null)
        {
            saved = new ShoppingPreference { OwnerId = owner };
            db.ShoppingPreferences.Add(saved);
        }
        saved.Document = JsonSerializer.Serialize(data);
        return Ok(data);
    });

    [HttpDelete("grocery/preferences")]
    public Task<IActionResult> DeletePreferences() => ForOwner(async owner =>
    {
        var saved = await db.ShoppingPreferences.FindAsync(owner);
        if (saved != null) db.ShoppingPreferences.Remove(saved);
        return NoContent();
    });

    [HttpPost("foodplan/week/preview")]
    public Task<IActionResult> Review([FromBody] WeekProposal proposal) => ForOwner(async owner =>
        Ok(await new WeeklyPlanner(db).Review(owner, proposal, null)));

    [HttpPost("foodplan/week/confirm")]
    public Task<IActionResult> Confirm([FromBody] WeekProposal proposal) => ForOwner(async owner =>
        Ok(await new WeeklyPlanner(db).Review(owner, proposal, Request.Headers.IfMatch.ToString())));

    [HttpGet("foodplan/week/receipt/{id}")]
    public Task<IActionResult> Receipt(Guid id) => ForOwner(async owner =>
    {
        var list = await new ShoppingStore(db).Find(owner);
        if (list == null) return NotFound();
        var op = await db.ShoppingOperations.FindAsync(list.Id, id);
        return op?.Kind == "planner" ? Ok(new { id, op.Version, op.CreatedUtc }) : NotFound();
    });

    [HttpGet("grocery/list")]
    public Task<IActionResult> Read() => ForOwner(async owner =>
    {
        var store = new ShoppingStore(db);
        var list = await store.Find(owner);
        var tag = ShoppingStore.Tag(list);
        Response.Headers.ETag = tag;
        if (Request.Headers.IfNoneMatch.ToString() == tag) return StatusCode(304);
        return Ok(await store.Read(list));
    });

    [HttpPost("grocery/list/preview")]
    public Task<IActionResult> Preview([FromBody] ShoppingChange change) => ForOwner(async owner =>
    {
        var store = new ShoppingStore(db);
        var list = await store.Find(owner);
        Response.Headers.ETag = ShoppingStore.Tag(list);
        return Ok(await store.Preview(list, change));
    });

    [HttpPost("grocery/list/changes")]
    public Task<IActionResult> Change([FromBody] ShoppingChange change) => ForOwner(async owner =>
    {
        var store = new ShoppingStore(db);
        return Ok(await store.Apply(owner, await store.Find(owner), Request.Headers.IfMatch.ToString(), change));
    });

    [HttpGet("account/getpantry")]
    public Task<IActionResult> GetPantry(Guid userId) => !User.Owns(userId) ? Task.FromResult<IActionResult>(Forbid("Bearer")) : ForOwner(async owner =>
    {
        var pantry = await PantryDocument.Open(db, owner);
        Response.Headers.ETag = pantry.Tag;
        return Ok(pantry.Items);
    }, pantry: true);

    [HttpPost("account/updatepantry")]
    public Task<IActionResult> UpdatePantry([FromBody] PantryUpdateViewModel model) =>
        !User.Owns(model.UserId) ? Task.FromResult<IActionResult>(Forbid("Bearer")) : ForOwner(async owner =>
    {
        var pantry = await PantryDocument.Open(db, owner);
        if (!Request.Headers.ContainsKey("If-Match")) return StatusCode(428);
        if (Request.Headers.IfMatch.ToString() != pantry.Tag) return StatusCode(412);
        pantry.Save(model.Items);
        Response.Headers.ETag = pantry.Tag;
        return Ok(pantry.Items);
    }, pantry: true);

    private async Task<IActionResult> ForOwner(Func<string, Task<IActionResult>> action, bool pantry = false)
    {
        if (!pantry && !config.GetValue<bool>("GrocerySync:Enabled")) return NotFound();
        var owner = User.AccountId();
        if (!Guid.TryParse(owner, out _)) return Unauthorized(new { code = "login_required" });
        if (!db.Database.IsRelational()) return StatusCode(503, new { code = "storage_unavailable" });

        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            // Lock an existing row even for a first write. This serializes list and pantry
            // writers across processes without ever locking another owner's documents.
            if (!await db.LockOwnerAsync(owner)) return Unauthorized();
            var result = await action(owner);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return result;
        }
        catch (ShoppingError e) { return StatusCode(e.Status, new { code = e.Message }); }
        catch (DbUpdateConcurrencyException) { return StatusCode(412, new { code = "stale_list" }); }
    }
}
