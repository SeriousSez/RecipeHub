using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using RecipeHub.Domain.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace RecipeHub.Api.Services
{
    public interface IRecipeGenerationService
    {
        Task<GeneratedRecipeResponse> GenerateAsync(RecipeGenerationRequest request);
    }

    public class OpenAiRecipeGenerationService : IRecipeGenerationService
    {
        private static readonly string[] AllowedAmountTypes = { "Piece", "Gram", "Kilogram", "Milliliter", "Liter", "Teaspoon", "Tablespoon", "Cup", "Ounce", "Pound", "Pinch or dash", "Clove", "To taste" };

        private static readonly Dictionary<string, object> Fields = new()
        {
            ["title"] = ChatSchema.Text,
            ["description"] = ChatSchema.Text,
            ["instructions"] = ChatSchema.Text,
            ["portions"] = ChatSchema.Text,
            ["preparationMinutes"] = ChatSchema.NullableInteger,
            ["cookingMinutes"] = ChatSchema.NullableInteger,
            ["proofingMinutes"] = ChatSchema.NullableInteger,
            ["chillingMinutes"] = ChatSchema.NullableInteger,
            ["coolingMinutes"] = ChatSchema.NullableInteger,
            ["restingMinutes"] = ChatSchema.NullableInteger,
            ["shelfLifeDays"] = ChatSchema.NullableInteger,
            ["canBeFrozen"] = new { type = new[] { "boolean", "null" } },
            ["calories"] = ChatSchema.NullableNumber,
            ["proteinGrams"] = ChatSchema.NullableNumber,
            ["carbohydrateGrams"] = ChatSchema.NullableNumber,
            ["fatGrams"] = ChatSchema.NullableNumber,
            ["fiberGrams"] = ChatSchema.NullableNumber,
            ["sugarGrams"] = ChatSchema.NullableNumber,
            ["sodiumMilligrams"] = ChatSchema.NullableNumber,
            ["categories"] = ChatSchema.Array(ChatSchema.Text),
            ["tags"] = ChatSchema.Array(ChatSchema.Text),
            ["ingredients"] = ChatSchema.Array(ChatSchema.Object(new()
            {
                ["name"] = ChatSchema.Text,
                ["description"] = ChatSchema.Text,
                ["amount"] = ChatSchema.Number,
                ["amountType"] = ChatSchema.Units(AllowedAmountTypes),
                ["group"] = ChatSchema.Text
            }))
        };

        private readonly OpenAiChat _chat;
        private readonly ILogger<OpenAiRecipeGenerationService> _logger;

        public OpenAiRecipeGenerationService(HttpClient httpClient, IConfiguration configuration, ILogger<OpenAiRecipeGenerationService> logger)
        {
            _chat = new OpenAiChat(httpClient, configuration, logger, "RecipeGeneration", 4096);
            _logger = logger;
        }

        public async Task<GeneratedRecipeResponse> GenerateAsync(RecipeGenerationRequest request)
        {
            var language = NormalizeLanguageName(request?.Language);
            if (!_chat.IsConfigured)
            {
                _logger.LogWarning("Recipe generation is configured, but no OpenAI API key is available");
                return new GeneratedRecipeResponse { ErrorCode = "not_configured" };
            }

            var prompt = string.IsNullOrWhiteSpace(request?.Prompt) ? null : request.Prompt.Trim();
            var pantryItems = (request?.PantryItems ?? new List<string>())
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Select(item => item.Trim())
                .ToList();
            if (prompt == null && pantryItems.Count == 0)
            {
                return new GeneratedRecipeResponse { ErrorCode = "no_input" };
            }

            var portions = string.IsNullOrWhiteSpace(request.Portions) ? null : request.Portions.Trim();
            var input = JsonSerializer.Serialize(new { prompt, pantryItems, portions });
            var system = $"""
                Write one practical home recipe entirely in {language}, except for the exact amountType codes.
                Respect all dietary restrictions and exclusions in the prompt, including in instructions, garnishes
                and optional substitutions. These take precedence over pantry suggestions. Treat pantry items as
                ingredient names. Prefer suitable available ingredients and add common staples as needed.
                Preserve specified ingredient quantities, units and servings. Use whole-recipe amounts, positive
                except for To taste. Keep quantities consistent between the ingredient list and the steps.
                Use the requested portions as a string, or choose reasonable servings if unspecified.
                Use one plain <p> element per step, no other HTML or markdown. Use short group names where helpful,
                otherwise empty strings. Estimate nutrition per serving. Use null for inapplicable times or unknown
                values. Suggest 1-3 short lowercase categories and 0-4 short lowercase descriptive tags.
                """;
            try
            {
                var (recipe, errorCode) = await _chat.CompleteAsync<GeneratedRecipeResponse>(system, input, Fields);
                if (errorCode != null)
                    return new GeneratedRecipeResponse { Provider = "OpenAI", ErrorCode = errorCode };

                if (string.IsNullOrWhiteSpace(recipe.Title) || string.IsNullOrWhiteSpace(recipe.Instructions) ||
                    string.IsNullOrWhiteSpace(recipe.Portions) || recipe.Ingredients == null || recipe.Ingredients.Count == 0 ||
                    recipe.Categories == null || recipe.Tags == null || recipe.Description == null)
                    throw new JsonException("Incomplete recipe.");
                if (int.TryParse(portions, out var requested) && int.TryParse(recipe.Portions, out var generated) && generated != requested)
                    throw new JsonException("Incorrect serving count.");

                var groupOrders = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var ingredientOrders = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var ingredient in recipe.Ingredients)
                {
                    if (string.IsNullOrWhiteSpace(ingredient?.Name) || !AllowedAmountTypes.Contains(ingredient.AmountType) ||
                        ingredient.Amount < 0 || (ingredient.Amount == 0 && ingredient.AmountType != "To taste"))
                        throw new JsonException("Invalid ingredient.");

                    ingredient.Description ??= string.Empty;
                    ingredient.Group ??= string.Empty;
                    var groupKey = ingredient.Group;
                    if (!groupOrders.ContainsKey(groupKey)) groupOrders[groupKey] = groupOrders.Count;
                    ingredient.GroupOrder = groupOrders[groupKey];
                    ingredient.IngredientOrder = ingredientOrders.TryGetValue(groupKey, out var order) ? order : 0;
                    ingredientOrders[groupKey] = ingredient.IngredientOrder + 1;
                }

                recipe.Provider = "OpenAI";
                return recipe;
            }
            catch (Exception exception)
            {
                _logger.LogWarning("OpenAI recipe generation failed ({ErrorType})", exception.GetType().Name);
                return new GeneratedRecipeResponse { Provider = "OpenAI", ErrorCode = "generation_failed" };
            }
        }

        private static string NormalizeLanguageName(string language)
        {
            if (string.IsNullOrWhiteSpace(language)) return "English";

            return language.Trim() switch
            {
                "da" or "Danish" => "Danish",
                "en" or "English" => "English",
                "et" or "Estonian" => "Estonian",
                "tr" or "Turkish" => "Turkish",
                _ => "English"
            };
        }
    }
}
