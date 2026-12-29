using RecipeHub.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using RecipeHub.ApplicationService.Services;
using RecipeHub.Domain.Models;
using RecipeHub.Domain.Responses;
using RecipeHub.Infrastructure;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.RateLimiting;
using RecipeHub.Api.Services;

namespace RecipeHub.Api.Controllers
{
    [ApiController]
    [Route("[controller]")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class RecipeController : Controller
    {
        private const string RecipeCacheVersionKey = "recipes:cache:version";
        private const string EngagementCacheVersionKey = "recipes:engagement:cache:version";
        private static readonly ConcurrentDictionary<string, byte> RefreshInProgress = new ConcurrentDictionary<string, byte>();
        private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(10);

        private readonly ILogger<RecipeController> _logger;
        private readonly IRecipeService _recipeService;
        private readonly IMemoryCache _memoryCache;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IHostEnvironment _hostEnvironment;
        private readonly RecipeHubContext _context;
        private readonly IRecipeNutritionEstimator _nutritionEstimator;
        private readonly IRecipeTranslationService _recipeTranslationService;
        private readonly IRecipeTranslationQueue _translationQueue;
        private readonly IRecipeGenerationService _recipeGenerationService;

        public RecipeController(ILogger<RecipeController> logger, IRecipeService recipeService, IMemoryCache memoryCache, IServiceScopeFactory scopeFactory, IHostEnvironment hostEnvironment, RecipeHubContext context, IRecipeNutritionEstimator nutritionEstimator, IRecipeTranslationService recipeTranslationService, IRecipeGenerationService recipeGenerationService, IRecipeTranslationQueue translationQueue)
        {
            _logger = logger;
            _recipeService = recipeService;
            _memoryCache = memoryCache;
            _scopeFactory = scopeFactory;
            _hostEnvironment = hostEnvironment;
            _context = context;
            _nutritionEstimator = nutritionEstimator;
            _recipeTranslationService = recipeTranslationService;
            _recipeGenerationService = recipeGenerationService;
            _translationQueue = translationQueue;
        }

        // The only reads bypassing withdrawal are bearer-only and scoped to the source creator.
        private IQueryable<Domain.Entities.Recipe.Recipe> OwnedIncludingPrivate()
        {
            var owner = User.AccountId();
            return _context.Recipes.IgnoreQueryFilters().AsNoTracking()
                .Where(r => owner != null && r.Creator.Id == owner);
        }

        [HttpGet("visibility"), Authorize(AuthenticationSchemes = "Bearer")]
        public async Task<IActionResult> Visibility() =>
            Ok(await OwnedIncludingPrivate().OrderBy(r => r.Title).Select(r => new
            {
                r.Id, r.Title, isPublic = !_context.PrivateRecipes.Any(p => p.RecipeId == r.Id)
            }).ToListAsync());

        [HttpGet("visibility/{id:guid}"), Authorize(AuthenticationSchemes = "Bearer")]
        public async Task<IActionResult> OwnerCopy(Guid id)
        {
            var recipe = await OwnedIncludingPrivate().Where(r => r.Id == id).Select(r => new
            {
                r.Id, r.Title, r.Description, r.Instructions, r.Portions, r.Language, image = r.Image.Url,
                ingredients = r.RecipeIngredients.OrderBy(i => i.GroupOrder).ThenBy(i => i.IngredientOrder)
                    .Select(i => new { i.Ingredient.Name, i.Amount, i.AmountType, i.Group })
            }).SingleOrDefaultAsync();
            return recipe == null ? NotFound() : Ok(recipe);
        }

        [HttpPut("visibility/{id:guid}"), Authorize(AuthenticationSchemes = "Bearer")]
        public async Task<IActionResult> SetVisibility(Guid id, [FromBody] bool isPublic)
        {
            var owner = User.AccountId();
            if (owner == null) return Unauthorized();
            await using var tx = _context.Database.IsRelational() ? await _context.Database.BeginTransactionAsync() : null;
            if (tx != null && !await _context.LockOwnerAsync(owner)) return Unauthorized();
            if (!await OwnedIncludingPrivate().AnyAsync(r => r.Id == id)) return NotFound();
            var marker = await _context.PrivateRecipes.SingleOrDefaultAsync(p => p.RecipeId == id);
            if (isPublic && marker != null) _context.PrivateRecipes.Remove(marker);
            if (!isPublic && marker == null) _context.PrivateRecipes.Add(new Domain.Entities.PrivateRecipe { RecipeId = id });
            await _context.SaveChangesAsync();
            if (tx != null) await tx.CommitAsync();
            BumpRecipeCacheVersion();
            return Ok(new { id, isPublic });
        }

        [HttpPost("estimate-nutrition")]
        [Authorize(AuthenticationSchemes = "Bearer")]
        public async Task<IActionResult> EstimateNutrition([FromBody] NutritionEstimateRequest request)
        {
            if (request?.Ingredients == null || request.Ingredients.Count == 0)
                return BadRequest("At least one ingredient is required.");

            return new OkObjectResult(await _nutritionEstimator.EstimateAsync(request));
        }

        [HttpPost("generate")]
        [Authorize(AuthenticationSchemes = "Bearer")]
        [EnableRateLimiting("RecipeGeneration")]
        public async Task<IActionResult> Generate([FromBody] RecipeGenerationRequest request)
        {
            if (request == null || (string.IsNullOrWhiteSpace(request.Prompt) && (request.PantryItems == null || request.PantryItems.Count == 0)))
                return BadRequest("Provide a prompt or pantry items to generate a recipe.");

            return new OkObjectResult(await _recipeGenerationService.GenerateAsync(request));
        }

        [HttpPost("create")]
        [Authorize(AuthenticationSchemes = "Bearer")]
        public async Task<IActionResult> Create([FromBody] RecipeViewModel model)
        {
            if (model == null || model.Ingredients == null || model.Ingredients.Any(i => i == null)) return BadRequest();
            if (!string.IsNullOrEmpty(model.Creator) && !IsCreator(model.Creator)) return Forbid();
            model.Creator = User.Identity.Name;
            if (model.Image == null || string.IsNullOrWhiteSpace(model.Image.Url))
            {
                ModelState.AddModelError(nameof(model.Image), "An image is required.");
            }

            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            if (!await CanonicalizeNewIngredientsAsync(model.Ingredients, model.Language,
                ingredient => ingredient.Name, (ingredient, name) => ingredient.Name = name,
                ingredient => ingredient.Language, (ingredient, language) => ingredient.Language = language))
            {
                return StatusCode(503, "New ingredient names could not be converted to canonical English. Please try again.");
            }

            var recipe = await _recipeService.Create(model, Guid.Parse(User.AccountId()));
            if (recipe == null)
                return BadRequest("Failed to create recipe!");

            TriggerIngredientImageGeneration(model?.Ingredients?.Select(i => i?.Name));
            TriggerTranslationRefresh(recipe.Id);

            BumpRecipeCacheVersion();

            return await Attributed(recipe);
        }

        [HttpPost("update")]
        [Authorize(AuthenticationSchemes = "Bearer")]
        public async Task<IActionResult> Update([FromBody] RecipeUpdateViewModel recipe)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            if (recipe == null || recipe.Ingredients?.Any(i => i == null) == true) return BadRequest();
            var target = await OwnedRecipeId(recipe.OldTitle, recipe.Creator);
            if (!target.HasValue) return NotFound();
            var lineIds = recipe.Ingredients?.Where(i => i?.RecipeIngredientId != null)
                .Select(i => i.RecipeIngredientId.Value).Distinct().ToList();
            if (lineIds?.Count > 0 && await _context.RecipeIngredients.CountAsync(i =>
                    i.Recipe.Id == target.Value && lineIds.Contains(i.Id)) != lineIds.Count)
                return NotFound();

            if (!await CanonicalizeNewIngredientsAsync(recipe.Ingredients, recipe.Language,
                ingredient => ingredient.Name, (ingredient, name) => ingredient.Name = name,
                ingredient => ingredient.Language, (ingredient, language) => ingredient.Language = language))
            {
                return StatusCode(503, "New ingredient names could not be converted to canonical English. Please try again.");
            }

            var result = await _recipeService.Update(recipe, target.Value, User.AccountId());
            if (result == null) return NotFound();

            BumpRecipeCacheVersion();

            _logger.LogTrace("Recipe has been updated! Recipe: {@Recipe}", result);
            if (result != null)
                TriggerTranslationRefresh(result.Id);

            return await Attributed(result);
        }

        [HttpPost("deleterecipeingredient")]
        [Authorize(AuthenticationSchemes = "Bearer")]
        public async Task<IActionResult> DeleteRecipeIngredient([FromBody] List<IngredientResponse> ingredients)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            if (ingredients == null || ingredients.Count == 0 || ingredients.Any(i => i?.RecipeIngredientId == null))
                return BadRequest();
            var ids = ingredients.Select(i => i.RecipeIngredientId.Value).Distinct().ToList();
            var owner = User.AccountId();
            if (await _context.RecipeIngredients.CountAsync(i => ids.Contains(i.Id) && i.Recipe.Creator.Id == owner) != ids.Count)
                return NotFound();

            foreach (var id in ids)
            {
                var result = await _recipeService.DeleteRecipeIngredient(id, owner);

                if (result == false)
                    return NotFound("Ingredient could not be found!");
            }

            BumpRecipeCacheVersion();

            _logger.LogTrace("Ingredients have been deleted! Ingredients: {@Ingredients}", ingredients);

            return new OkResult();
        }

        [HttpPost("addingredients")]
        [Authorize(AuthenticationSchemes = "Bearer")]
        public async Task<IActionResult> AddIngredients([FromBody] List<IngredientResponse> ingredients, string title, string creator)
        {
            var target = await OwnedRecipeId(title, creator);
            if (!target.HasValue) return NotFound();
            if (ingredients == null || ingredients.Any(i => i == null)) return BadRequest();
            if (!await CanonicalizeNewIngredientsAsync(ingredients, "English",
                ingredient => ingredient.Name, (ingredient, name) => ingredient.Name = name,
                ingredient => ingredient.Language, (ingredient, language) => ingredient.Language = language))
            {
                return StatusCode(503, "New ingredient names could not be converted to canonical English. Please try again.");
            }

            var recipe = await _recipeService.AddIngredients(ingredients, target.Value, User.AccountId());
            if (recipe == null)
                return BadRequest("Failed to add new ingredients to recipe!");

            TriggerIngredientImageGeneration(ingredients?.Select(i => i?.Name));
            TriggerTranslationRefresh(recipe.Id);
            BumpRecipeCacheVersion();

            return await Attributed(recipe);
        }

        private bool IsCreator(string creator) =>
            string.Equals(creator, User.Identity.Name, StringComparison.OrdinalIgnoreCase);

        // Older editors address a recipe by title. Resolve only within the signed-in
        // account and refuse ambiguous matches before doing any work or provider calls.
        private async Task<Guid?> OwnedRecipeId(string title, string creator)
        {
            if (!IsCreator(creator) || string.IsNullOrWhiteSpace(title)) return null;
            var owner = User.AccountId();
            var ids = await _context.Recipes.Where(r => r.Creator.Id == owner && r.Title == title)
                .Select(r => r.Id).Take(2).ToListAsync();
            return ids.Count == 1 ? ids[0] : null;
        }

        private async Task<bool> CanonicalizeNewIngredientsAsync<T>(
            IEnumerable<T> ingredients,
            string fallbackLanguage,
            Func<T, string> getName,
            Action<T, string> setName,
            Func<T, string> getLanguage,
            Action<T, string> setLanguage)
        {
            var submittedIngredients = (ingredients ?? Enumerable.Empty<T>())
                .Where(ingredient => !string.IsNullOrWhiteSpace(getName(ingredient)))
                .ToList();
            if (submittedIngredients.Count == 0) return true;

            var existingNames = await _context.Ingredients
                .AsNoTracking()
                .Select(ingredient => ingredient.Name)
                .ToListAsync();
            var canonicalByName = existingNames
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            var unknownIngredients = new List<T>();

            foreach (var ingredient in submittedIngredients)
            {
                var submittedName = getName(ingredient).Trim();
                if (canonicalByName.TryGetValue(submittedName, out var existingName))
                {
                    setName(ingredient, existingName);
                    setLanguage(ingredient, "English");
                }
                else
                {
                    setName(ingredient, submittedName);
                    unknownIngredients.Add(ingredient);
                }
            }

            foreach (var languageGroup in unknownIngredients.GroupBy(ingredient =>
                         string.IsNullOrWhiteSpace(getLanguage(ingredient)) ? fallbackLanguage : getLanguage(ingredient),
                         StringComparer.OrdinalIgnoreCase))
            {
                if (string.Equals(languageGroup.Key, "English", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var ingredient in languageGroup)
                    {
                        setName(ingredient, getName(ingredient).Trim());
                        setLanguage(ingredient, "English");
                    }

                    continue;
                }

                var canonicalNames = await _recipeTranslationService.CanonicalizeIngredientNamesAsync(
                    languageGroup.Select(getName), languageGroup.Key);
                if (canonicalNames == null) return false;

                foreach (var ingredient in languageGroup)
                {
                    if (!canonicalNames.TryGetValue(getName(ingredient), out var canonicalName)) return false;
                    setName(ingredient, canonicalByName.TryGetValue(canonicalName, out var existingName) ? existingName : canonicalName);
                    setLanguage(ingredient, "English");
                }
            }

            return true;
        }

        private void TriggerIngredientImageGeneration(IEnumerable<string> ingredientNames)
        {
            var names = ingredientNames?
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (names == null || names.Count == 0)
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var ingredientService = scope.ServiceProvider.GetRequiredService<IIngredientService>();

                    foreach (var ingredientName in names)
                    {
                        var ingredient = await ingredientService.GetByName(ingredientName);
                        if (ingredient?.Image?.Url == null)
                        {
                            var result = await ingredientService.RegenerateImage(ingredientName);
                            if (!result.Updated)
                            {
                                _logger.LogWarning("Background image generation skipped/failed for ingredient {IngredientName}. Error: {Error}", ingredientName, result.Error);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Background ingredient image generation failed");
                }
            });
        }

        [Authorize(AuthenticationSchemes = "Bearer")]
        [HttpPost("delete")]
        public async Task<IActionResult> Delete([FromBody] List<Guid> recipeIds)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            if (recipeIds == null || recipeIds.Count == 0) return BadRequest();
            var ids = recipeIds.Distinct().ToList();
            var owner = User.AccountId();
            // Authorize the complete batch before the first deletion.
            if (await _context.Recipes.CountAsync(r => ids.Contains(r.Id) && r.Creator.Id == owner) != ids.Count)
                return NotFound();

            foreach (var id in ids)
            {
                if (await _recipeService.Delete(id, owner) == null) return NotFound();
            }

            BumpRecipeCacheVersion();

            _logger.LogTrace("Recipes have been deleted! RecipeIds: {@RecipeIds}", recipeIds);

            var cleanedRecipes = await _recipeService.GetAll();

            return Ok(await Attributed(cleanedRecipes.Select(WithImageLink)));
        }

        [AllowAnonymous]
        [HttpGet("get")]
        public async Task<IActionResult> Get(string title, string creator)
        {
            var cacheVersion = GetRecipeCacheVersion();
            var cacheKey = $"recipes:get:{title?.Trim().ToLowerInvariant()}:{creator?.Trim().ToLowerInvariant()}:v{cacheVersion}";
            if (_memoryCache.TryGetValue(cacheKey, out RecipeResponse cachedRecipe))
            {
                return await Attributed(cachedRecipe);
            }

            var recipe = await _recipeService.Get(title, creator);
            if (recipe == null)
            {
                _logger.LogError("Failed to fetch recipe!");
                return new NotFoundObjectResult("Failed to fetch recipe!");
            }

            _memoryCache.Set(cacheKey, recipe, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = CacheTtl
            });

            _logger.LogTrace("Recipe fetched! Recipe: {@Recipe}", recipe);
            return await Attributed(recipe);
        }

        // Old links may have been shared in any UI language. Return only the
        // candidate names so the client can use the original slug algorithm.
        [AllowAnonymous]
        [HttpGet("legacy/{prefix}")]
        public async Task<IActionResult> LegacyCandidates(string prefix)
        {
            if (prefix.Length != 8 || !prefix.All(Uri.IsHexDigit)) return BadRequest();
            var candidates = (await GetAllRecipesCachedAsync())
                .Where(r => r.Id.ToString().StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            var titles = candidates.ToDictionary(r => r.Id, r => new HashSet<string> { r.Title });
            if (candidates.Count > 1)
            {
                foreach (var language in RecipeLanguages.Supported)
                {
                    var stored = await _recipeTranslationService.GetAvailableStoredTranslationsAsync(candidates, language);
                    foreach (var match in stored.Values) titles[match.Id].Add(match.Title);
                }
            }
            return Ok(titles.Select(t => new { Id = t.Key, Titles = t.Value }));
        }

        [AllowAnonymous]
        [HttpGet("getbyid/{id}")]
        public async Task<IActionResult> GetById(string id)
        {
            var recipe = await GetCachedRecipeByIdAsync(id);

            if (recipe == null)
            {
                _logger.LogError("Failed to fetch recipe by id! Id: {RecipeId}", id);
                return new NotFoundObjectResult("Failed to fetch recipe!");
            }

            _logger.LogTrace("Recipe fetched by id! Recipe: {@Recipe}", recipe);
            return await Attributed(recipe);
        }

        [AllowAnonymous]
        [HttpGet("getbyid/{id}/translation")]
        [EnableRateLimiting("RecipeTranslations")]
        public async Task<IActionResult> GetTranslation(Guid id, string language)
        {
            var recipe = await GetCachedRecipeByIdAsync(id.ToString());
            if (recipe == null || !await _context.Recipes.AnyAsync(r => r.Id == id)) return NotFound();

            try
            {
                recipe = await _recipeTranslationService.TranslateAsync(recipe, RecipeLanguages.Normalize(language));
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Serving source after translation lookup failed for {RecipeId}", id);
            }
            return await Attributed(recipe);
        }

        private async Task<RecipeResponse> GetCachedRecipeByIdAsync(string id)
        {
            var cacheVersion = GetRecipeCacheVersion();
            var cacheKey = $"recipes:getbyid:{id}:v{cacheVersion}";
            if (_memoryCache.TryGetValue(cacheKey, out RecipeResponse cachedRecipe)) return cachedRecipe;

            RecipeResponse recipe;
            if (Guid.TryParse(id, out var recipeId))
            {
                recipe = await _recipeService.Get(recipeId);
            }
            else
            {
                var shortId = id?.Replace("-", string.Empty);
                recipe = await _recipeService.GetByShortId(shortId);
            }

            if (recipe != null)
            {
                _memoryCache.Set(cacheKey, recipe, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = CacheTtl
                });
            }

            return recipe;
        }

        [AllowAnonymous]
        [HttpGet("getallbycreator")]
        public async Task<IActionResult> GetAllByCreator(string creator)
        {
            var cacheVersion = GetRecipeCacheVersion();
            var cacheKey = $"recipes:getallbycreator:{creator?.ToLowerInvariant()}:v{cacheVersion}";
            if (_memoryCache.TryGetValue(cacheKey, out RecipeCacheEntry cachedRecipes))
            {
                if (DateTimeOffset.UtcNow - cachedRecipes.RefreshedAt > RefreshAfter)
                {
                    TriggerBackgroundRefresh(cacheKey, async service => (await service.GetAll(creator)).ToList());
                }

                return Ok(await Attributed(cachedRecipes.Data.Select(WithImageLink)));
            }

            var recipes = (await _recipeService.GetAll(creator)).ToList();
            if (recipes == null)
            {
                _logger.LogError("Failed to fetch recipes!");
                return new NotFoundObjectResult("Failed to fetch recipes!");
            }

            _memoryCache.Set(cacheKey, new RecipeCacheEntry(recipes, DateTimeOffset.UtcNow), new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = CacheTtl
            });

            _logger.LogTrace("Recipes fetched! Recipes: {@Recipes}", recipes);
            return Ok(await Attributed(recipes.Select(WithImageLink)));
        }

        [AllowAnonymous]
        [HttpGet("getall")]
        public async Task<IActionResult> GetAll() => Ok(await Attributed((await GetAllRecipesCachedAsync()).Select(WithImageLink)));

        // Only the current recipe owner can grant a link. Do this once per result set,
        // after localization and cache lookup, without changing shared or stored DTOs.
        private async Task<List<RecipeResponse>> Attributed(IEnumerable<RecipeResponse> source)
        {
            var rows = source.ToList();
            if (rows.Count == 0) return rows;
            var ids = rows.Select(r => r.Id).ToArray();
            var credits = await _context.Recipes.AsNoTracking().Where(r => ids.Contains(r.Id))
                .Select(r => new {
                    r.Id, Name = r.Creator.UserName,
                    Visible = r.Creator != null && r.Creator.UserName != null &&
                        !_context.PublicProfiles.Any(p => p.UserId == r.Creator.Id && !p.IsPublic)
                }).ToDictionaryAsync(r => r.Id);
            return rows.Where(r => credits.ContainsKey(r.Id)).Select(r => r with
            {
                Creator = credits[r.Id].Name, CreatorPublic = credits[r.Id].Visible
            }).ToList();
        }

        private async Task<IActionResult> Attributed(RecipeResponse recipe)
        {
            var current = (await Attributed(new[] { recipe })).SingleOrDefault();
            return current == null ? NotFound() : Ok(current);
        }

        // Cache source DTOs without request-specific hosts or multi-megabyte data URIs.
        private RecipeResponse WithImageLink(RecipeResponse recipe)
        {
            if (recipe.Image == null) return recipe;
            var origin = HttpContext == null ? "" : $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            return recipe with
            {
                Image = new ImageResponse
                {
                    Id = recipe.Image.Id,
                    Caption = recipe.Image.Caption,
                    Url = $"{origin}/recipe/image/{recipe.Id}?v={(recipe.LastUpdated ?? recipe.Created).Ticks}"
                }
            };
        }

        [AllowAnonymous]
        [HttpGet("getallbyingredient")]
        public async Task<IActionResult> GetAllByIngredient(IngredientResponse ingredient)
        {
            var users = await _recipeService.GetAllByIngredient(ingredient);
            if (users == null)
            {
                _logger.LogError("Failed to fetch recipes by ingredient!");
                return new NotFoundObjectResult("Failed to fetch recipes by ingredient!");
            }

            _logger.LogTrace("Recipes fetched! Recipes: {@Recipes}", users);
            return Ok(await Attributed(users));
        }

        [AllowAnonymous]
        [HttpGet("getallwithingredients")]
        public async Task<IActionResult> GetAllWithIngredients(string language = "English")
        {
            var cacheVersion = GetRecipeCacheVersion();
            var cacheKey = $"recipes:getallwithingredients:v{cacheVersion}";
            if (!_memoryCache.TryGetValue(cacheKey, out RecipeCacheEntry cachedRecipes))
            {
                var allRecipes = (await _recipeService.GetAllWithIngredients()).ToList();
                cachedRecipes = new RecipeCacheEntry(allRecipes, DateTimeOffset.UtcNow);
                _memoryCache.Set(cacheKey, cachedRecipes, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = CacheTtl
                });
            }

            // A selector should never queue generation for an entire catalogue.
            var visible = await PublishedOnly(cachedRecipes.Data);
            var localized = await _recipeTranslationService.GetAvailableStoredTranslationsAsync(
                visible, RecipeLanguages.Normalize(language), includeFallbacks: true);
            return Ok(await Attributed(visible.Select(recipe => WithImageLink(localized[recipe.Id] with { Portions = recipe.Portions }))));
        }

        [AllowAnonymous]
        [HttpGet("paged")]
        [EnableRateLimiting("RecipeTranslations")]
        public async Task<IActionResult> GetPaged(
            int page = 1,
            int pageSize = 9,
            string search = null,
            string category = null,
            string tag = null,
            string sortBy = "created",
            bool ascending = false,
            string creator = null,
            string favoriteIds = null,
            string language = "English",
            bool? canBeFrozen = null)
        {
            try
            {
                language = RecipeLanguages.Normalize(language);
                page = page < 1 ? 1 : page;
                pageSize = pageSize < 1 ? 9 : pageSize;

                var pagedCacheKey = $"recipes:paged:{HttpContext?.Request.Host}:{GetRecipeCacheVersion()}:{page}:{pageSize}:{search}:{category}:{tag}:{sortBy}:{ascending}:{creator}:{favoriteIds}:{language}:{canBeFrozen}";
                // A cached page also contains derived categories, tags and counts.
                if (_memoryCache.TryGetValue(pagedCacheKey, out RecipePagedResponse cachedPage)
                    && !await _context.PrivateRecipes.AnyAsync())
                    return Ok(cachedPage with { Items = await Attributed(cachedPage.Items) });

                var allRecipes = await GetAllRecipesCachedAsync();
                var engagementByRecipe = await GetRecipeEngagementStatsAsync();

                var availableCategories = allRecipes
                    .SelectMany(r => r.Categories ?? new List<string>())
                    .Where(c => !string.IsNullOrWhiteSpace(c))
                    .Select(c => c.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var availableTags = allRecipes
                    .SelectMany(r => r.Tags ?? new List<string>())
                    .Where(t => !string.IsNullOrWhiteSpace(t))
                    .Select(t => t.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                IEnumerable<RecipeResponse> filtered = allRecipes;

                if (!string.IsNullOrWhiteSpace(creator))
                {
                    filtered = filtered.Where(r => string.Equals(r.Creator, creator, StringComparison.OrdinalIgnoreCase));
                }

                if (!string.IsNullOrWhiteSpace(favoriteIds))
                {
                    var ids = favoriteIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    filtered = filtered.Where(r => ids.Contains(r.Id.ToString()));
                }

                if (canBeFrozen.HasValue)
                {
                    filtered = filtered.Where(r => r.CanBeFrozen == canBeFrozen.Value);
                }

                if (!string.IsNullOrWhiteSpace(category) && !string.Equals(category, "all", StringComparison.OrdinalIgnoreCase))
                {
                    var selectedCategories = SplitFilterValues(category);
                    filtered = filtered.Where(r => selectedCategories.All(selected =>
                        (r.Categories ?? new List<string>()).Any(value => !string.IsNullOrWhiteSpace(value) && string.Equals(value.Trim(), selected, StringComparison.OrdinalIgnoreCase))));
                }

                if (!string.IsNullOrWhiteSpace(tag) && !string.Equals(tag, "all", StringComparison.OrdinalIgnoreCase))
                {
                    var selectedTags = SplitFilterValues(tag);
                    filtered = filtered.Where(r => selectedTags.All(selected =>
                        (r.Tags ?? new List<string>()).Any(value => !string.IsNullOrWhiteSpace(value) && string.Equals(value.Trim(), selected, StringComparison.OrdinalIgnoreCase))));
                }

                if (!string.IsNullOrWhiteSpace(search))
                {
                    var term = search.Trim();
                    filtered = filtered.Where(r =>
                        Contains(r.Title, term) ||
                        Contains(r.Creator, term) ||
                        Contains(r.Description, term) ||
                        Contains(r.Instructions, term) ||
                        (r.Categories ?? new List<string>()).Any(c => Contains(c, term)) ||
                        (r.Tags ?? new List<string>()).Any(t => Contains(t, term)) ||
                        (r.Ingredients ?? new List<IngredientResponse>()).Any(i => Contains(i.Name, term)));
                }

                var sortComparer = GetCultureStringComparer(language);
                var sortTitleTranslations = string.Equals(sortBy, "title", StringComparison.OrdinalIgnoreCase)
                    ? await _recipeTranslationService.GetAvailableStoredTranslationsAsync(allRecipes.ToList(), language)
                    : null;

                string GetSortTitle(RecipeResponse recipe) => sortTitleTranslations != null && sortTitleTranslations.TryGetValue(recipe.Id, out var translated) ? translated.Title : recipe.Title;

                filtered = sortBy?.ToLowerInvariant() switch
                {
                    "title" => ascending ? filtered.OrderBy(GetSortTitle, sortComparer) : filtered.OrderByDescending(GetSortTitle, sortComparer),
                    "creator" => ascending ? filtered.OrderBy(r => r.Creator, sortComparer) : filtered.OrderByDescending(r => r.Creator, sortComparer),
                    "time" => ascending ? filtered.OrderBy(GetTotalRecipeMinutes) : filtered.OrderByDescending(GetTotalRecipeMinutes),
                    "protein" => ascending
                        ? filtered.OrderBy(r => r.ProteinGrams.HasValue ? 0 : 1).ThenBy(r => r.ProteinGrams)
                        : filtered.OrderBy(r => r.ProteinGrams.HasValue ? 0 : 1).ThenByDescending(r => r.ProteinGrams),
                    "carbohydrates" => ascending
                        ? filtered.OrderBy(r => r.CarbohydrateGrams.HasValue ? 0 : 1).ThenBy(r => r.CarbohydrateGrams)
                        : filtered.OrderBy(r => r.CarbohydrateGrams.HasValue ? 0 : 1).ThenByDescending(r => r.CarbohydrateGrams),
                    "fiber" => ascending
                        ? filtered.OrderBy(r => r.FiberGrams.HasValue ? 0 : 1).ThenBy(r => r.FiberGrams)
                        : filtered.OrderBy(r => r.FiberGrams.HasValue ? 0 : 1).ThenByDescending(r => r.FiberGrams),
                    "rating" => ascending
                        ? filtered.OrderBy(r => GetEngagement(r.Id, engagementByRecipe).AverageRating.HasValue ? 0 : 1).ThenBy(r => GetEngagement(r.Id, engagementByRecipe).AverageRating).ThenByDescending(r => GetEngagement(r.Id, engagementByRecipe).RatingCount)
                        : filtered.OrderBy(r => GetEngagement(r.Id, engagementByRecipe).AverageRating.HasValue ? 0 : 1).ThenByDescending(r => GetEngagement(r.Id, engagementByRecipe).AverageRating).ThenByDescending(r => GetEngagement(r.Id, engagementByRecipe).RatingCount),
                    "popularity" => ascending
                        ? filtered.OrderBy(r => GetEngagement(r.Id, engagementByRecipe).MadeCount)
                        : filtered.OrderByDescending(r => GetEngagement(r.Id, engagementByRecipe).MadeCount),
                    _ => ascending ? filtered.OrderBy(r => r.Created) : filtered.OrderByDescending(r => r.Created),
                };

                var filteredList = filtered.ToList();
                var pageSources = filteredList.Skip((page - 1) * pageSize).Take(pageSize).ToList();
                var localized = await LocalizeRecipesAsync(pageSources, language, sortTitleTranslations);
                var pageItems = localized.Select(recipe =>
                    CreatePagedRecipeResponse(recipe, GetEngagement(recipe.Id, engagementByRecipe))).ToList();

                var response = new RecipePagedResponse
                {
                    Items = pageItems,
                    TotalCount = filteredList.Count,
                    Page = page,
                    PageSize = pageSize,
                    AvailableCategories = availableCategories,
                    AvailableTags = availableTags
                };

                if (localized.All(r => RecipeLanguages.Normalize(r.Language) == language))
                    _memoryCache.Set(pagedCacheKey, response, CacheTtl);

                return Ok(response with { Items = await Attributed(pageItems) });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to fetch paged recipes. Page: {Page}, PageSize: {PageSize}", page, pageSize);
                return new ObjectResult("Unable to load recipes right now. Please try again.")
                {
                    StatusCode = 500
                };
            }
        }

        [AllowAnonymous]
        [HttpGet("engagement/{recipeId:guid}")]
        public async Task<IActionResult> GetEngagement(Guid recipeId)
        {
            if (!await _context.Recipes.AsNoTracking().AnyAsync(recipe => recipe.Id == recipeId))
                return NotFound();

            var stats = await GetRecipeEngagementAsync(recipeId, User?.AccountId());
            return new OkObjectResult(stats);
        }

        [HttpGet("recommendations")]
        [Authorize(AuthenticationSchemes = "Bearer")]
        public async Task<IActionResult> GetRecommendations(int limit = 3, string language = "English")
        {
            var accountId = User?.AccountId();
            var user = await _context.Users.SingleOrDefaultAsync(item => item.Id == accountId);
            if (user == null)
                return Unauthorized();

            limit = Math.Clamp(limit, 1, 12);
            var madeRecipeIds = await _context.RecipeRatings
                .Where(item => item.UserId == user.Id)
                .Select(item => item.RecipeId)
                .ToListAsync();

            var allRecipes = await GetAllRecipesCachedAsync();
            var engagementByRecipe = await GetRecipeEngagementStatsAsync();
            var recommendations = allRecipes
                .Where(recipe => !madeRecipeIds.Contains(recipe.Id))
                .OrderBy(recipe => GetEngagement(recipe.Id, engagementByRecipe).AverageRating.HasValue ? 0 : 1)
                .ThenByDescending(recipe => GetEngagement(recipe.Id, engagementByRecipe).AverageRating)
                .ThenByDescending(recipe => GetEngagement(recipe.Id, engagementByRecipe).RatingCount)
                .ThenByDescending(recipe => GetEngagement(recipe.Id, engagementByRecipe).MadeCount)
                .Take(limit).ToList();

            var localized = await LocalizeRecipesAsync(recommendations, RecipeLanguages.Normalize(language));
            return Ok(await Attributed(localized.Select(recipe => CreatePagedRecipeResponse(recipe, GetEngagement(recipe.Id, engagementByRecipe)))));
        }

        [HttpPost("engagement")]
        [Authorize(AuthenticationSchemes = "Bearer")]
        public async Task<IActionResult> SaveEngagement([FromBody] RecipeEngagementViewModel model)
        {
            if (model == null || (model.Rating.HasValue && (model.Rating < 1 || model.Rating > 5)))
                return BadRequest("Rating must be between 1 and 5.");

            var accountId = User?.AccountId();
            var user = await _context.Users.SingleOrDefaultAsync(item => item.Id == accountId);
            if (user == null)
                return Unauthorized();

            if (!await _context.Recipes.AnyAsync(recipe => recipe.Id == model.RecipeId))
                return NotFound();

            var engagement = await _context.RecipeRatings
                .SingleOrDefaultAsync(item => item.RecipeId == model.RecipeId && item.UserId == user.Id);

            if (engagement == null)
            {
                engagement = new Domain.Entities.Recipe.RecipeRating
                {
                    Id = Guid.NewGuid(),
                    RecipeId = model.RecipeId,
                    UserId = user.Id
                };
                _context.RecipeRatings.Add(engagement);
            }

            engagement.Rating = model.Rating;
            await _context.SaveChangesAsync();

            return new OkObjectResult(await GetRecipeEngagementAsync(model.RecipeId, user.Id));
        }

        [AllowAnonymous]
        [HttpGet("image/{recipeId:guid}")]
        public async Task<IActionResult> GetRecipeImage(Guid recipeId)
        {
            var imageUrl = await _context.Recipes.AsNoTracking()
                .Where(recipe => recipe.Id == recipeId)
                .Select(recipe => recipe.Image.Url)
                .SingleOrDefaultAsync(HttpContext.RequestAborted);

            IActionResult result;
            if (!string.IsNullOrWhiteSpace(imageUrl) && !IsDataUri(imageUrl))
                result = Redirect(imageUrl);
            else if (TryDecodeDataUri(imageUrl, out var contentType, out var imageBytes))
                result = File(imageBytes, contentType);
            else
            {
                Response.Headers.CacheControl = "no-store";
                return NotFound();
            }

            Response.Headers.CacheControl = "no-store";
            return result;
        }

        private static bool Contains(string value, string term)
        {
            return !string.IsNullOrEmpty(value) && value.Contains(term, StringComparison.OrdinalIgnoreCase);
        }

        private static int GetTotalRecipeMinutes(RecipeResponse recipe)
        {
            return (recipe.PreparationMinutes ?? 0) +
                (recipe.CookingMinutes ?? 0) +
                (recipe.ProofingMinutes ?? 0) +
                (recipe.ChillingMinutes ?? 0) +
                (recipe.CoolingMinutes ?? 0) +
                (recipe.RestingMinutes ?? 0);
        }

        private static StringComparer GetCultureStringComparer(string language) =>
            StringComparer.Create(RecipeLanguages.Culture(language), ignoreCase: true);

        private async Task<List<RecipeResponse>> LocalizeRecipesAsync(List<RecipeResponse> recipes, string language,
            Dictionary<Guid, RecipeResponse> stored = null)
        {
            stored ??= await _recipeTranslationService.GetAvailableStoredTranslationsAsync(recipes, language);
            var missing = recipes.Where(r => RecipeLanguages.Normalize(r.Language) != language && !stored.ContainsKey(r.Id))
                .Select(r => r.Id).ToList();
            if (missing.Count > 0) _translationQueue.Enqueue(missing, language);
            return recipes.Select(r => stored.GetValueOrDefault(r.Id, r)).ToList();
        }

        private static List<string> SplitFilterValues(string value)
        {
            return value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(item => !string.Equals(item, "all", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private RecipeResponse CreatePagedRecipeResponse(RecipeResponse recipe, RecipeEngagementResponse engagement)
        {
            var image = WithImageLink(recipe).Image;

            return new RecipeResponse
            {
                Id = recipe.Id,
                Title = recipe.Title,
                Creator = recipe.Creator,
                Description = recipe.Description,
                Language = recipe.Language,
                Portions = recipe.Portions,
                TaxonomyLabels = recipe.TaxonomyLabels,
                PreparationMinutes = recipe.PreparationMinutes,
                CookingMinutes = recipe.CookingMinutes,
                ProofingMinutes = recipe.ProofingMinutes,
                ChillingMinutes = recipe.ChillingMinutes,
                CoolingMinutes = recipe.CoolingMinutes,
                RestingMinutes = recipe.RestingMinutes,
                CanBeFrozen = recipe.CanBeFrozen,
                Calories = recipe.Calories,
                ProteinGrams = recipe.ProteinGrams,
                CarbohydrateGrams = recipe.CarbohydrateGrams,
                FatGrams = recipe.FatGrams,
                FiberGrams = recipe.FiberGrams,
                SugarGrams = recipe.SugarGrams,
                SodiumMilligrams = recipe.SodiumMilligrams,
                MadeCount = engagement.MadeCount,
                AverageRating = engagement.AverageRating,
                RatingCount = engagement.RatingCount,
                Categories = recipe.Categories,
                Tags = recipe.Tags,
                Created = recipe.Created,
                LastUpdated = recipe.LastUpdated,
                Image = image
            };
        }

        private async Task<Dictionary<Guid, RecipeEngagementResponse>> GetRecipeEngagementStatsAsync()
        {
            var cacheVersion = GetRecipeCacheVersion();
            var cacheKey = $"recipes:engagement:{cacheVersion}";
            if (_memoryCache.TryGetValue(cacheKey, out Dictionary<Guid, RecipeEngagementResponse> cachedStats))
                return cachedStats;

            var stats = await _context.RecipeRatings
                .AsNoTracking()
                .GroupBy(item => item.RecipeId)
                .Select(group => new
                {
                    RecipeId = group.Key,
                    MadeCount = group.Count(),
                    RatingCount = group.Count(item => item.Rating.HasValue),
                    AverageRating = group.Where(item => item.Rating.HasValue).Average(item => (decimal?)item.Rating)
                })
                .ToDictionaryAsync(item => item.RecipeId, item => new RecipeEngagementResponse
                {
                    MadeCount = item.MadeCount,
                    RatingCount = item.RatingCount,
                    AverageRating = item.AverageRating
                });

            _memoryCache.Set(cacheKey, stats, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = CacheTtl
            });
            return stats;
        }

        private async Task<RecipeEngagementResponse> GetRecipeEngagementAsync(Guid recipeId, string accountId)
        {
            var ratings = _context.RecipeRatings.AsNoTracking().Where(item => item.RecipeId == recipeId);
            var response = await ratings
                .GroupBy(item => item.RecipeId)
                .Select(group => new RecipeEngagementResponse
                {
                    MadeCount = group.Count(),
                    RatingCount = group.Count(item => item.Rating.HasValue),
                    AverageRating = group.Where(item => item.Rating.HasValue).Average(item => (decimal?)item.Rating)
                })
                .SingleOrDefaultAsync() ?? new RecipeEngagementResponse();

            if (!string.IsNullOrWhiteSpace(accountId))
            {
                var userRating = await ratings
                    .Where(item => item.UserId == accountId)
                    .Select(item => new { item.Rating })
                    .SingleOrDefaultAsync();
                response.HasMade = userRating != null;
                response.UserRating = userRating?.Rating;
            }

            return response;
        }

        private static RecipeEngagementResponse GetEngagement(Guid recipeId, IReadOnlyDictionary<Guid, RecipeEngagementResponse> engagementByRecipe)
        {
            return engagementByRecipe.TryGetValue(recipeId, out var engagement)
                ? engagement
                : new RecipeEngagementResponse();
        }

        private static bool IsDataUri(string value)
        {
            return value?.StartsWith("data:", StringComparison.OrdinalIgnoreCase) == true;
        }

        private static bool TryDecodeDataUri(string value, out string contentType, out byte[] bytes)
        {
            contentType = null;
            bytes = null;

            if (!IsDataUri(value))
                return false;

            var separatorIndex = value.IndexOf(',');
            if (separatorIndex < 0)
                return false;

            var metadata = value.Substring(5, separatorIndex - 5);
            if (!metadata.EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
                return false;

            contentType = metadata.Substring(0, metadata.Length - ";base64".Length);
            if (!contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                return false;

            try
            {
                bytes = Convert.FromBase64String(value.Substring(separatorIndex + 1));
                return bytes.Length > 0;
            }
            catch (FormatException)
            {
                contentType = null;
                bytes = null;
                return false;
            }
        }

        // Cache entries can outlive a publication change on another worker.
        // Query only withdrawal IDs and never mutate the shared source list.
        private async Task<List<RecipeResponse>> PublishedOnly(List<RecipeResponse> cached)
        {
            var withdrawn = (await _context.PrivateRecipes.Select(p => p.RecipeId).ToListAsync()).ToHashSet();
            return withdrawn.Count == 0 ? cached : cached.Where(r => !withdrawn.Contains(r.Id)).ToList();
        }

        private string AllRecipesCacheKey() => $"recipes:getall:v{GetRecipeCacheVersion()}";

        private async Task<List<RecipeResponse>> GetAllRecipesCachedAsync()
        {
            var cacheKey = AllRecipesCacheKey();
            if (_memoryCache.TryGetValue(cacheKey, out RecipeCacheEntry cachedRecipes))
            {
                if (DateTimeOffset.UtcNow - cachedRecipes.RefreshedAt > RefreshAfter)
                {
                    TriggerBackgroundRefresh(cacheKey, async service => (await service.GetAll()).ToList());
                }

                return await PublishedOnly(cachedRecipes.Data);
            }

            var recipes = (await _recipeService.GetAll()).ToList();
            _memoryCache.Set(cacheKey, new RecipeCacheEntry(recipes, DateTimeOffset.UtcNow), new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = CacheTtl
            });

            return recipes;
        }

        private int GetRecipeCacheVersion()
        {
            if (_memoryCache.TryGetValue(RecipeCacheVersionKey, out int version))
            {
                return version;
            }

            _memoryCache.Set(RecipeCacheVersionKey, 0);
            return 0;
        }

        private void BumpRecipeCacheVersion()
        {
            var nextVersion = GetRecipeCacheVersion() + 1;
            _memoryCache.Set(RecipeCacheVersionKey, nextVersion);
        }

        private void TriggerBackgroundRefresh(string cacheKey, Func<IRecipeService, Task<List<RecipeResponse>>> refreshFactory)
        {
            if (!RefreshInProgress.TryAdd(cacheKey, 0))
                return;

            _ = Task.Run(async () =>
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var recipeService = scope.ServiceProvider.GetRequiredService<IRecipeService>();
                    var refreshedData = await refreshFactory(recipeService);

                    _memoryCache.Set(cacheKey, new RecipeCacheEntry(refreshedData, DateTimeOffset.UtcNow), new MemoryCacheEntryOptions
                    {
                        AbsoluteExpirationRelativeToNow = CacheTtl
                    });
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Background recipe cache refresh failed for key {CacheKey}", cacheKey);
                }
                finally
                {
                    RefreshInProgress.TryRemove(cacheKey, out _);
                }
            });
        }

        private void TriggerTranslationRefresh(Guid recipeId)
        {
            _translationQueue.Enqueue(new[] { recipeId });
        }

        private sealed class RecipeCacheEntry
        {
            public RecipeCacheEntry(List<RecipeResponse> data, DateTimeOffset refreshedAt)
            {
                Data = data;
                RefreshedAt = refreshedAt;
            }

            public List<RecipeResponse> Data { get; }
            public DateTimeOffset RefreshedAt { get; }
        }
    }
}
