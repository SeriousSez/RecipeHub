using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using RecipeHub.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using RecipeHub.ApplicationService.Interfaces;
using RecipeHub.Api.Services;
using System.Linq;
using RecipeHub.Domain.Models;
using RecipeHub.Api.Security;
using System;
using System.Threading.Tasks;

namespace RecipeHub.Api.Controllers
{
    [ApiController]
    [Route("[controller]")]
    [Authorize(AuthenticationSchemes = "Bearer")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class FoodPlanController : Controller
    {
        private readonly IFoodPlanService _foodPlanService;

        private readonly IRecipeTranslationService _translations;

        private readonly RecipeHubContext _db;

        public FoodPlanController(IFoodPlanService foodPlanService, IRecipeTranslationService translations, RecipeHubContext db)
        {
            _db = db;
            _translations = translations;
            _foodPlanService = foodPlanService;
        }

        [HttpGet]
        public async Task<IActionResult> Get(string start, string end = null, string language = null)
        {
            var resolvedUserId = User.AccountId();
            if (resolvedUserId == null) return Unauthorized();
            if (!PlanningPeriod.Parse(start, end, out var period)) return BadRequest(new { code = "invalid_period" });

            var entries = await _foodPlanService.Get(resolvedUserId, period.Start, period.End);
            if (!string.IsNullOrWhiteSpace(language))
            {
                var recipes = entries.Where(e => e.Recipe != null).Select(e => e.Recipe).DistinctBy(r => r.Id).ToList();
                var localized = await _translations.GetAvailableStoredTranslationsAsync(recipes, language);
                foreach (var entry in entries)
                    if (localized.TryGetValue(entry.RecipeId, out var recipe)) entry.Recipe = recipe;
            }
            var privateMeals = await _db.WeeklyMeals.AsNoTracking().Where(x => x.OwnerId == resolvedUserId
                && x.PlannedDate >= period.Start && x.PlannedDate <= period.End).ToListAsync();
            return Ok(entries.Concat(privateMeals.Select(WeeklyPlanner.Entry))
                .OrderBy(x => x.OccurrenceDate).ThenBy(x => x.Position));
        }

        [HttpPost]
        public Task<IActionResult> Create([FromBody] FoodPlanEntryViewModel model) =>
            Write(() => CreateCore(model));

        private async Task<IActionResult> CreateCore([FromBody] FoodPlanEntryViewModel model)
        {
            if (!IsValid(model, out var validationError)) return BadRequest(validationError);

            var resolvedUserId = User.AccountId();
            if (resolvedUserId == null) return Unauthorized();

            var created = await _foodPlanService.Create(resolvedUserId, model);
            if (created == null) return BadRequest("User or recipe could not be found.");

            return Ok(created);
        }

        [HttpPut("{id}")]
        public Task<IActionResult> Update(Guid id, [FromBody] FoodPlanEntryViewModel model) =>
            Write(() => UpdateCore(id, model));

        private async Task<IActionResult> UpdateCore(Guid id, [FromBody] FoodPlanEntryViewModel model)
        {
            if (!IsValid(model, out var validationError)) return BadRequest(validationError);

            var resolvedUserId = User.AccountId();
            if (resolvedUserId == null) return Unauthorized();

            model.Id = id;
            var updated = await _foodPlanService.Update(resolvedUserId, model);
            if (updated == null) return NotFound("Food plan entry could not be found.");

            return Ok(updated);
        }

        [HttpDelete("{id}")]
        public Task<IActionResult> Delete(Guid id) =>
            Write(() => DeleteCore(id));

        private async Task<IActionResult> DeleteCore(Guid id)
        {
            var resolvedUserId = User.AccountId();
            if (resolvedUserId == null) return Unauthorized();

            var meal = await _db.WeeklyMeals.SingleOrDefaultAsync(m => m.OwnerId == resolvedUserId && m.Id == id);
            if (meal != null)
            {
                _db.Remove(meal);
                await _db.SaveChangesAsync();
                return Ok();
            }
            return await _foodPlanService.Delete(resolvedUserId, id) ? Ok() : NotFound();
        }

        private async Task<IActionResult> Write(Func<Task<IActionResult>> action)
        {
            if (!_db.Database.IsRelational()) return await action();
            await using var tx = await _db.Database.BeginTransactionAsync();
            if (!await _db.LockOwnerAsync(User.AccountId())) return Unauthorized();
            var result = await action();
            await tx.CommitAsync();
            return result;
        }

        private static bool IsValid(FoodPlanEntryViewModel model, out string error)
        {
            error = null;
            if (model == null)
            {
                error = "A food plan entry is required.";
                return false;
            }

            if (model.RecipeId == Guid.Empty)
            {
                error = "A recipe is required.";
                return false;
            }

            if (model.PlannedDate == default)
            {
                error = "A planned date is required.";
                return false;
            }

            if (model.Servings < 1)
            {
                error = "At least one serving is required.";
                return false;
            }

            if (model.RepeatUntil.HasValue && model.RepeatUntil.Value.Date < model.PlannedDate.Date)
            {
                error = "Repeat-until date must be on or after the planned date.";
                return false;
            }

            return true;
        }
    }
}
