using RecipeHub.Api.Security;
using System;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using RecipeHub.ApplicationService.Services;
using RecipeHub.Domain.Models;
using System.Threading.Tasks;

namespace RecipeHub.Api.Controllers
{
    [ApiController]
    [Route("[controller]")]
    [Authorize(AuthenticationSchemes = "Bearer")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class FavoriteController : Controller
    {
        private readonly ILogger<FavoriteController> _logger;
        private readonly IFavoriteService _favoriteService;

        public FavoriteController(ILogger<FavoriteController> logger, IFavoriteService favoriteService)
        {
            _logger = logger;
            _favoriteService = favoriteService;
        }

        [HttpGet("get")]
        public async Task<IActionResult> Get(string username)
        {
            if (!IsCurrentUser(username)) return Forbid();
            // Another creator can withdraw a recipe on a different worker at any time.
            // Always read through the current Recipe query filter.
            var favorites = await _favoriteService.Get(Guid.Parse(User.AccountId()));
            _logger.LogTrace("Favorites fetched! Favorites: {@Favorites}", favorites);
            return new OkObjectResult(favorites);
        }

        [HttpGet("isfavored")]
        public async Task<IActionResult> IsFavored(string username, string title, string creator)
        {
            if (!IsCurrentUser(username)) return Forbid();
            var favorites = await _favoriteService.IsFavored(Guid.Parse(User.AccountId()), title, creator);

            _logger.LogTrace("Favorites fetched! Favorites: {@Favorites}", favorites);
            return new OkObjectResult(favorites);
        }

        [HttpPost("recipe")]
        public async Task<IActionResult> Recipe([FromBody] FavoriteRecipeViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            if (!IsCurrentUser(model.UserName)) return Forbid();
            if (model.Recipe == null) return BadRequest();
            var ingredient = await _favoriteService.Recipe(Guid.Parse(User.AccountId()), model);
            if (ingredient == null)
                return BadRequest("Failed to add Recipe to Favorites!");

            return new OkResult();
        }

        [HttpPost("ingredient")]
        public async Task<IActionResult> Ingredient([FromBody] FavoriteIngredientViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            if (!IsCurrentUser(model.UserName)) return Forbid();
            if (model.Ingredient == null) return BadRequest();
            var ingredient = await _favoriteService.Ingredient(Guid.Parse(User.AccountId()), model);
            if (ingredient == null)
                return BadRequest("Failed to add Ingredient to Favorites!");

            return new OkResult();
        }

        private bool IsCurrentUser(string username) =>
            string.Equals(User.Identity.Name, username, StringComparison.OrdinalIgnoreCase);
    }
}
