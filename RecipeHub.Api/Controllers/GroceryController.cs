using RecipeHub.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging;
using RecipeHub.Api.Services;
using RecipeHub.Domain.Models;
using System;
using RecipeHub.Infrastructure;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading.Tasks;

namespace RecipeHub.Api.Controllers
{
    [Route("[controller]")]
    [Authorize(AuthenticationSchemes = "Bearer")]
    public class GroceryController : Controller
    {
        private readonly ILogger<GroceryController> _logger;
        private readonly IGroceryOfferService _groceryOfferService;
        private readonly RecipeHubContext _context;

        public GroceryController(ILogger<GroceryController> logger, IGroceryOfferService groceryOfferService, RecipeHubContext context)
        {
            _logger = logger;
            _groceryOfferService = groceryOfferService;
            _context = context;
        }

        // Retire the broken legacy persistence paths without touching the old tables.
        [HttpGet("getgrocerylists")]
        public IActionResult RetiredList(string userId)
        {
            var owner = User.AccountId();
            if (string.IsNullOrEmpty(owner) || owner != userId) return Forbid("Bearer");
            return StatusCode(410);
        }

        [HttpPost("createplan"), HttpPost("creategrocerylist")]
        public IActionResult RetiredWrite([FromBody] GroceryListViewModel model) =>
            model != null && !User.Owns(model.UserId) ? Forbid("Bearer") : StatusCode(410);

        [HttpPost("categoryfeedback"), EnableRateLimiting("GroceryOffers"), RequestSizeLimit(4096)]
        public async Task<IActionResult> SaveCategoryFeedback([FromBody] GroceryCategoryFeedbackViewModel model)
        {
            if (model == null || (model.Rating != -1 && model.Rating != 1) || string.IsNullOrWhiteSpace(model.IngredientName) || string.IsNullOrWhiteSpace(model.Category) ||
                model.IngredientName.Length > 100 || model.Category.Length > 200)
            {
                return BadRequest(new { code = "invalid_feedback" });
            }

            var ingredientName = NormalizeFeedbackValue(model.IngredientName);
            var category = NormalizeFeedbackValue(model.Category);
            var feedback = await _context.GroceryCategoryFeedback
                .SingleOrDefaultAsync(item => item.IngredientName == ingredientName && item.Category == category);

            if (feedback == null)
            {
                feedback = new Domain.Entities.Grocery.GroceryCategoryFeedback
                {
                    Id = Guid.NewGuid(),
                    IngredientName = ingredientName,
                    Category = category,
                    ApprovalCount = model.Rating == 1 ? 1 : 0,
                    RejectionCount = model.Rating == -1 ? 1 : 0
                };
                _context.GroceryCategoryFeedback.Add(feedback);
            }
            else
            {
                if (model.Rating == 1) feedback.ApprovalCount++;
                else feedback.RejectionCount++;
            }

            await _context.SaveChangesAsync();
            return Ok();
        }

        private static string NormalizeFeedbackValue(string value) => string.Join(' ', value.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

        [AllowAnonymous]
        [EnableRateLimiting("GroceryOffers")]
        [HttpPost("nearbyoffers")]
        [RequestSizeLimit(100000)]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> FindNearbyOffers([FromBody] GroceryOfferSearchViewModel model)
        {
            if (!ModelState.IsValid || model?.IngredientNames == null || model.IngredientNames.Count == 0 || model.IngredientNames.Count > 50 ||
                new[] { model.PreferredChains, model.ExcludedChains, model.Avoid }.Any(list =>
                    list == null || list.Count > 30 || list.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 60)) ||
                !double.IsFinite(model.Latitude) || !double.IsFinite(model.Longitude) || !double.IsFinite(model.RadiusKm) ||
                model.IngredientNames.Any(name => string.IsNullOrWhiteSpace(name) || name.Length > 100) ||
                model.Latitude < -90 || model.Latitude > 90 || model.Longitude < -180 || model.Longitude > 180 ||
                model.RadiusKm <= 0 || model.RadiusKm > 50)
            {
                return BadRequest(new { code = "invalid_request" });
            }

            // Refining a category re-ranks the same underlying catalogue data.
            model.ForceRefresh = false;
            if (!_groceryOfferService.IsConfigured(model))
            {
                return StatusCode(503, new { code = "grocery_provider_not_configured" });
            }

            try
            {
                return Ok(await _groceryOfferService.FindNearbyOffersAsync(model));
            }
            catch (GroceryOfferProviderException exception)
            {
                _logger.LogWarning("Grocery offer search failed with upstream status {StatusCode}", exception.StatusCode);
                return StatusCode(503, new { code = exception.StatusCode == 429 ? "grocery_provider_rate_limited" : "grocery_provider_unavailable" });
            }
            catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
            {
                return StatusCode(499);
            }
            catch (Exception exception)
            {
                _logger.LogError("Grocery offer search failed ({Type})", exception.GetType().Name);
                return StatusCode(503, new { code = "grocery_provider_unavailable" });
            }
        }

    }
}
