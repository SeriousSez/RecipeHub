using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using RecipeHub.Api.Services;
using RecipeHub.Domain.Models;
using System.Net;
using System.Text.Json;
using Xunit;

namespace RecipeHub.AiTests;

public class OpenAiFeatureTests : IDisposable
{
    private readonly MockProvider _provider = new();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly IConfiguration _config = new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string> { ["OPENAI_API_KEY"] = "mock-key" }).Build();
    private readonly TestLogger<RecipeNutritionEstimator> _nutritionLog = new();
    private readonly TestLogger<OpenAiIngredientPhotoRecognitionService> _photoLog = new();
    private readonly TestLogger<OpenAiRecipeGenerationService> _recipeLog = new();
    private readonly HttpClient _client;

    public OpenAiFeatureTests() => _client = new HttpClient(_provider);
    public void Dispose()
    {
        _client.Dispose();
        _cache.Dispose();
    }

    private RecipeNutritionEstimator Nutrition => new(_client, _config, _cache, _nutritionLog);
    private OpenAiIngredientPhotoRecognitionService Photos => new(_client, _config, _photoLog);
    private OpenAiRecipeGenerationService Recipes => new(_client, _config, _recipeLog);

    private static NutritionEstimateRequest Rice(bool withOil = false)
    {
        var request = new NutritionEstimateRequest
        {
            Portions = 2,
            Instructions = "Serve without draining.",
            Ingredients = { new() { Name = "Cooked long-grain white rice", Amount = 200, AmountType = "Gram" } }
        };
        if (withOil) request.Ingredients.Add(new() { Name = "Olive oil", Amount = 20, AmountType = "Gram" });
        return request;
    }

    private static object Estimate(bool withOil = false)
    {
        var rice = new
        {
            index = 0, gramsPerUnit = 1, retainedFraction = 1,
            per100g = new { calories = 130, proteinGrams = 2.69m, carbohydrateGrams = 28.17m, fatGrams = 0.28m,
                fiberGrams = 0.4m, sugarGrams = 0.05m, sodiumMilligrams = 1 }
        };
        var oil = new
        {
            index = 1, gramsPerUnit = 1, retainedFraction = 1,
            per100g = new { calories = 884, proteinGrams = 0, carbohydrateGrams = 0, fatGrams = 100,
                fiberGrams = 0, sugarGrams = 0, sodiumMilligrams = 0 }
        };
        return new { items = withOil ? new object[] { oil, rice } : new object[] { rice } };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Nutrition_scales_known_per_100g_values_and_reuses_them_across_serving_sizes(bool withOil)
    {
        var request = Rice(withOil);
        _provider.Reply(Estimate(withOil));
        var estimate = await Nutrition.EstimateAsync(request);
        request.Portions = 4;
        Assert.Equal(estimate.Calories / 2, (await Nutrition.EstimateAsync(request)).Calories);
        var body = Assert.Single(_provider.Requests);
        CheckContract(body, "NutritionEstimation", 4096);
        var input = JsonSerializer.Deserialize<JsonElement>(body.GetProperty("messages")[1].GetProperty("content").GetString());
        Assert.False(input.TryGetProperty("portions", out _));
        Assert.Equal(request.Instructions, input.GetProperty("instructions").GetString());
        var ingredients = input.GetProperty("ingredients");
        Assert.Equal(200, ingredients[0].GetProperty("Amount").GetInt32());
        Assert.Equal("Gram", ingredients[0].GetProperty("AmountType").GetString());
        if (withOil) Assert.Equal(20, ingredients[1].GetProperty("Amount").GetInt32());
        Assert.Equal(130m + (withOil ? 20 * 8.84m / 2 : 0), estimate.Calories);
        Assert.Equal(2.69m, estimate.ProteinGrams);
        Assert.Equal(28.17m, estimate.CarbohydrateGrams);
        Assert.Equal(withOil ? 10.28m : 0.28m, estimate.FatGrams);
        Assert.Equal(1, estimate.SodiumMilligrams);
        Assert.Equal(request.Ingredients.Count, estimate.EstimatedIngredientCount);
        Assert.Equal(100, estimate.CoveragePercent);
        Assert.Contains("123 input, 20 cached, 42 output, 0 reasoning, 10 cache writes", Assert.Single(_nutritionLog.Messages));
    }

    [Theory]
    [InlineData("Kilogram", "0.02", 1, 88.4)]
    [InlineData("Tablespoon", "2", 13.5, 119.34)]
    public async Task Nutrition_handles_mass_volume_discarded_oil_and_partial_coverage(string unit, string quantity, decimal grams, decimal calories)
    {
        var request = Rice(withOil: true);
        request.Portions = 1;
        request.Ingredients[1].AmountType = unit;
        request.Ingredients[1].Amount = decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture);
        _provider.Reply(new { items = new[]
        {
            new { index = 1, gramsPerUnit = grams, retainedFraction = 0.5,
                per100g = new { calories = 884, proteinGrams = 0, carbohydrateGrams = 0, fatGrams = 100,
                    fiberGrams = 0, sugarGrams = 0, sodiumMilligrams = 0 } }
        } });
        var result = await Nutrition.EstimateAsync(request);
        Assert.Equal(calories, result.Calories);
        Assert.Equal(50, result.CoveragePercent);
        Assert.Equal(request.Ingredients[0].Name, Assert.Single(result.UnmatchedIngredients));
    }

    [Fact]
    public async Task Usda_fallback_still_uses_measured_quantity_and_portions_when_no_key_is_configured()
    {
        _config["OPENAI_API_KEY"] = "";
        _config["NutritionEstimation:AllowUsdaFallback"] = "true";
        _config["NutritionEstimation:UsdaBaseUrl"] = "https://example.invalid/mock-usda";
        _provider.Response = """
            {"foods":[{"fdcId":1}],"foodNutrients":[{"nutrient":{"name":"Energy","unitName":"kcal"},"amount":130}]}
            """;
        var result = await Nutrition.EstimateAsync(Rice());
        Assert.Equal("USDA", result.Provider);
        Assert.Equal(130, result.Calories);
        Assert.Equal(100, result.CoveragePercent);
        Assert.Null(_provider.Authorization);
        Assert.Equal("/mock-usda/food/1", _provider.Endpoint.AbsolutePath);
    }

    [Fact]
    public async Task Model_changes_bypass_the_cache_and_keep_settings_independent()
    {
        _provider.Reply(Estimate());
        await Nutrition.EstimateAsync(Rice());
        _config["NutritionEstimation:OpenAIModel"] = " custom-nutrition ";
        _config["NutritionEstimation:OpenAIMaxTokens"] = "512";
        _config["RecipeGeneration:OpenAIModel"] = "custom-recipe";
        _config["RecipeGeneration:OpenAIMaxTokens"] = "9999999";
        _config["IngredientPhotoRecognition:OpenAIModel"] = "custom-vision";
        _config["IngredientPhotoRecognition:OpenAIMaxTokens"] = "-1";
        await Nutrition.EstimateAsync(Rice());
        _provider.Reply(Recipe("Rice", "Mix", "rice", "oil"));
        await Recipes.GenerateAsync(new() { PantryItems = { "rice" } });
        _provider.Reply(new { items = Array.Empty<object>() });
        Assert.Empty((await Photos.RecognizeAsync(Milk())).Items);
        Assert.Equal(new[] { "gpt-6-luna", "custom-nutrition", "custom-recipe", "custom-vision" },
            _provider.Requests.Select(b => b.GetProperty("model").GetString()));
        Assert.Equal(new[] { 4096, 512, 4096, 2048 }, _provider.Requests.Select(b => b.GetProperty("max_completion_tokens").GetInt32()));
        Assert.All(_provider.Requests.Skip(1), b => Assert.False(b.TryGetProperty("reasoning_effort", out _)));
    }

    private static string Image(string file) =>
        Convert.ToBase64String(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Images", file)));

    private static IngredientPhotoRecognitionRequest Milk() => new()
    {
        Language = "Danish",
        Images = { new() { ImageBase64 = Image("milk.jpg") } }
    };

    [Fact]
    public async Task Identical_photos_are_only_sent_once()
    {
        var request = Milk();
        request.Images.Add(Milk().Images[0]);
        _provider.Reply(new { items = Array.Empty<object>() });
        Assert.Null((await Photos.RecognizeAsync(request)).ErrorCode);
        var parts = Assert.Single(_provider.Requests).GetProperty("messages")[1].GetProperty("content");
        Assert.Equal(2, parts.GetArrayLength());
    }

    [Fact]
    public async Task Photo_preserves_multiple_data_urls_and_normalizes_distinct_items()
    {
        var request = Milk();
        request.Images.Add(new() { ContentType = "image/png", ImageBase64 = Image("food.png") });
        _provider.Reply(new
        {
            items = new object[]
            {
                new { name = " Mælk ", amount = 1, amountType = "Liter", expirationDate = "2027-01-03" },
                new { name = "mælk", amount = 1, amountType = "Liter", expirationDate = "2027-01-03" },
                new { name = "Æg", amount = (decimal?)null, amountType = "Piece", expirationDate = "2027-02-29" }
            }
        });
        var result = await Photos.RecognizeAsync(request);
        var body = Assert.Single(_provider.Requests);
        CheckContract(body, "IngredientPhotoRecognition", 2048);
        var parts = body.GetProperty("messages")[1].GetProperty("content");
        Assert.Equal(3, parts.GetArrayLength());
        Assert.Contains("Danish", parts[0].GetProperty("text").GetString());
        for (var index = 0; index < request.Images.Count; index++)
        {
            var image = request.Images[index];
            var part = parts[index + 1];
            Assert.Equal("image_url", part.GetProperty("type").GetString());
            Assert.Equal("high", part.GetProperty("image_url").GetProperty("detail").GetString());
            Assert.Equal($"data:{image.ContentType};base64,{image.ImageBase64}", part.GetProperty("image_url").GetProperty("url").GetString());
        }
        Assert.Equal(2, result.Items.Count);
        Assert.Equal("Mælk", result.Items[0].Name);
        Assert.Equal(1m, result.Items[0].Amount);
        Assert.Equal("Liter", result.Items[0].AmountType);
        Assert.Equal("2027-01-03", result.Items[0].ExpirationDate);
        Assert.Null(result.Items[1].Amount);
        Assert.Null(result.Items[1].ExpirationDate);
    }

    private static object Recipe(string title, string step, string rice, string oil, int amount = 200) => new
    {
        title, description = title, instructions = $"<p>{step}</p>", portions = "2",
        preparationMinutes = 5, cookingMinutes = 10, proofingMinutes = (int?)null, chillingMinutes = (int?)null,
        coolingMinutes = (int?)null, restingMinutes = (int?)null, shelfLifeDays = 1, canBeFrozen = true,
        calories = 218.4, proteinGrams = 2.69, carbohydrateGrams = 28.17, fatGrams = 10.28,
        fiberGrams = 0.4, sugarGrams = 0.05, sodiumMilligrams = 1,
        categories = new[] { "lunch" }, tags = new[] { "vegan" },
        ingredients = new[]
        {
            new { name = rice, description = "", amount, amountType = "Gram", group = "" },
            new { name = oil, description = "", amount = 20, amountType = "Gram", group = "" }
        }
    };

    [Theory]
    [InlineData("da", "Danish", "Ris med olie", "Bland ris og olie.", "ris", "olivenolie")]
    [InlineData("en", "English", "Rice with oil", "Mix the rice and oil.", "rice", "olive oil")]
    [InlineData("et", "Estonian", "Riis õliga", "Sega riis ja õli.", "riis", "oliiviõli")]
    [InlineData("tr", "Turkish", "Zeytinyağlı pilav", "Pirinci ve yağı karıştırın.", "pirinç", "zeytinyağı")]
    public async Task Generation_preserves_language_diet_servings_and_quantities(
        string code, string language, string title, string step, string rice, string oil)
    {
        _provider.Reply(Recipe(title, step, rice, oil));
        const string prompt = "Vegan and gluten-free. Exactly 200 g cooked rice and 20 g olive oil. No dairy.";
        var recipe = await Recipes.GenerateAsync(new()
        {
            Language = code, Prompt = prompt, Portions = "2", PantryItems = { "milk", "butter", "rice" }
        });
        var body = Assert.Single(_provider.Requests);
        CheckContract(body, "RecipeGeneration", 4096);
        var messages = body.GetProperty("messages");
        var system = messages[0].GetProperty("content").GetString();
        Assert.Contains(language, system);
        Assert.Contains("dietary restrictions", system);
        var data = JsonSerializer.Deserialize<JsonElement>(messages[1].GetProperty("content").GetString());
        Assert.Equal(prompt, data.GetProperty("prompt").GetString());
        Assert.Equal("2", data.GetProperty("portions").GetString());
        Assert.Equal("butter", data.GetProperty("pantryItems")[1].GetString());
        Assert.Null(recipe.ErrorCode);
        Assert.Equal(title, recipe.Title);
        Assert.Equal($"<p>{step}</p>", recipe.Instructions);
        Assert.Equal("2", recipe.Portions);
        Assert.Equal(new[] { rice, oil }, recipe.Ingredients.Select(i => i.Name));
        Assert.Equal(new[] { 200m, 20m }, recipe.Ingredients.Select(i => i.Amount));
        Assert.All(recipe.Ingredients, i => Assert.Equal("Gram", i.AmountType));
        Assert.Equal(1, recipe.Ingredients[1].IngredientOrder);
        Assert.Equal(218.4m, recipe.Calories);
        Assert.Null(recipe.ProofingMinutes);
        Assert.True(recipe.CanBeFrozen);
    }

    [Fact]
    public async Task Missing_credentials_or_inputs_never_call_the_provider()
    {
        _config["OPENAI_API_KEY"] = " ";
        Assert.Equal("not_configured", (await Recipes.GenerateAsync(new() { Prompt = "Soup" })).ErrorCode);
        Assert.Equal("not_configured", (await Photos.RecognizeAsync(Milk())).ErrorCode);
        Assert.Equal(0, (await Nutrition.EstimateAsync(Rice())).EstimatedIngredientCount);
        _config["NutritionEstimation:OpenAIApiKey"] = "shared";
        Assert.Equal("no_input", (await Recipes.GenerateAsync(new() { Prompt = " " })).ErrorCode);
        Assert.Equal("no_images", (await Photos.RecognizeAsync(new())).ErrorCode);
        Assert.Equal(0, (await Nutrition.EstimateAsync(new())).EstimatedIngredientCount);
        Assert.Empty(_provider.Requests);
    }

    [Fact]
    public async Task Shared_key_and_custom_endpoint_are_respected()
    {
        _config["OPENAI_API_KEY"] = "";
        _config["AIImageGeneration:OpenAIApiKey"] = "shared";
        _config["IngredientPhotoRecognition:OpenAIEndpoint"] = "https://example.invalid/chat";
        _config["IngredientPhotoRecognition:OpenAIModel"] = " ";
        _provider.Reply(new { items = Array.Empty<object>() });
        var empty = await Photos.RecognizeAsync(Milk());
        Assert.Null(empty.ErrorCode);
        Assert.Empty(empty.Items);
        Assert.Equal("Bearer shared", _provider.Authorization);
        Assert.Equal("https://example.invalid/chat", _provider.Endpoint.AbsoluteUri);
        CheckContract(Assert.Single(_provider.Requests), "IngredientPhotoRecognition", 2048);
    }

    [Theory]
    [InlineData(429, "{\"error\":{\"code\":\"insufficient_quota\"}}", "insufficient_quota")]
    [InlineData(429, "busy", "rate_limit_exceeded")]
    [InlineData(400, "{\"error\":{\"type\":\"invalid_request_error\"}}", "invalid_request_error")]
    [InlineData(401, "{\"error\":{\"message\":\"SECRET\"}}", "provider_error")]
    [InlineData(503, "<html>SECRET</html>", "provider_error")]
    public async Task Http_errors_are_not_retried_or_logged_verbatim(int status, string body, string expected)
    {
        _provider.Status = (HttpStatusCode)status;
        _provider.Response = body;
        Assert.Equal(expected, (await Photos.RecognizeAsync(Milk())).ErrorCode);
        Assert.Equal(expected, (await Recipes.GenerateAsync(new() { Prompt = "SECRET" })).ErrorCode);
        Assert.Equal(expected, (await Nutrition.EstimateAsync(Rice())).ErrorCode);
        Assert.Equal(3, _provider.Requests.Count);
        Assert.All(_photoLog.Messages.Concat(_recipeLog.Messages).Concat(_nutritionLog.Messages), message =>
        {
            Assert.DoesNotContain("SECRET", message);
            Assert.DoesNotContain("mock-key", message);
        });
    }

    [Theory]
    [InlineData("length", null)]
    [InlineData("content_filter", null)]
    [InlineData("stop", "refused")]
    public async Task Incomplete_responses_are_rejected_even_with_parseable_content(string finish, string refusal)
    {
        _provider.Reply(Estimate(), finish, refusal);
        Assert.Equal(0, (await Nutrition.EstimateAsync(Rice())).EstimatedIngredientCount);
        Assert.Single(_provider.Requests);
        Assert.Contains("42 output", _nutritionLog.Messages.First());
        _provider.Reply(Estimate());
        Assert.Equal(130, (await Nutrition.EstimateAsync(Rice())).Calories);
        Assert.Equal(2, _provider.Requests.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    [InlineData("{\"choices\":[]}")]
    [InlineData("{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":\"{}\"}}]}")]
    public async Task Timeout_and_malformed_output_never_create_a_draft_or_pantry_items(string response)
    {
        _provider.Response = response;
        Assert.Equal("generation_failed", (await Recipes.GenerateAsync(new() { Prompt = "Rice" })).ErrorCode);
        Assert.Equal("recognition_failed", (await Photos.RecognizeAsync(Milk())).ErrorCode);
        Assert.Equal(2, _provider.Requests.Count);
    }

    [Fact]
    public async Task Invalid_counts_or_measured_amounts_do_not_reach_the_ui()
    {
        _provider.Reply(Estimate(withOil: true));
        Assert.Equal(0, (await Nutrition.EstimateAsync(Rice())).EstimatedIngredientCount);
        _provider.Reply(Recipe("Rice", "Mix", "rice", "oil", amount: 0));
        Assert.Equal("generation_failed", (await Recipes.GenerateAsync(new() { Prompt = "Rice" })).ErrorCode);
        _provider.Reply(Recipe("Rice", "Mix", "rice", "oil"));
        Assert.Equal("generation_failed", (await Recipes.GenerateAsync(new() { Prompt = "Rice", Portions = "4" })).ErrorCode);
    }

    private static void CheckContract(JsonElement body, string feature, int maxTokens)
    {
        Assert.Equal("gpt-6-luna", body.GetProperty("model").GetString());
        Assert.Equal(maxTokens, body.GetProperty("max_completion_tokens").GetInt32());
        Assert.Equal("none", body.GetProperty("reasoning_effort").GetString());
        Assert.False(body.TryGetProperty("temperature", out _));
        Assert.False(body.TryGetProperty("max_tokens", out _));
        var format = body.GetProperty("response_format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        var schema = format.GetProperty("json_schema");
        Assert.True(schema.GetProperty("strict").GetBoolean());
        Assert.Equal(feature, schema.GetProperty("name").GetString());
        CheckObject(schema.GetProperty("schema"));
        static void CheckObject(JsonElement node)
        {
            Assert.False(node.GetProperty("additionalProperties").GetBoolean());
            var fields = node.GetProperty("properties").EnumerateObject().ToList();
            Assert.Equal(fields.Select(f => f.Name), node.GetProperty("required").EnumerateArray().Select(v => v.GetString()));
            foreach (var field in fields)
            {
                var child = field.Value.TryGetProperty("items", out var item) ? item : field.Value;
                if (child.TryGetProperty("properties", out _)) CheckObject(child);
            }
        }
    }

    private sealed class TestLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = new();
        public IDisposable BeginScope<TState>(TState state) => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception error, Func<TState, Exception, string> formatter)
            => Messages.Add(formatter(state, error));
    }

    private sealed class MockProvider : HttpMessageHandler
    {
        public List<JsonElement> Requests { get; } = new();
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Response { get; set; }
        public string Authorization { get; private set; }
        public Uri Endpoint { get; private set; }

        public void Reply(object result, string finish = "stop", string refusal = null) =>
            Response = JsonSerializer.Serialize(new
            {
                choices = new[] { new { finish_reason = finish, message = new { content = JsonSerializer.Serialize(result), refusal } } },
                usage = new { prompt_tokens = 123, completion_tokens = 42, prompt_tokens_details = new { cached_tokens = 20, cache_write_tokens = 10 } }
            });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Content != null)
                Requests.Add(JsonSerializer.Deserialize<JsonElement>(await request.Content.ReadAsStringAsync(token)));
            Authorization = request.Headers.Authorization?.ToString();
            Endpoint = request.RequestUri;
            if (Response == null) throw new TaskCanceledException("timeout");
            return new HttpResponseMessage(Status) { Content = new StringContent(Response) };
        }
    }
}
