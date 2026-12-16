using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace RecipeHub.Api.Services
{
    internal sealed class OpenAiChat
    {
        private static readonly JsonSerializerOptions OutputOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        private readonly HttpClient _client;
        private readonly ILogger _logger;
        private readonly string _feature;
        private readonly string _apiKey;
        private readonly string _endpoint;
        private readonly int _maxTokens;

        public string Model { get; }
        public bool IsConfigured => !string.IsNullOrEmpty(_apiKey);

        public OpenAiChat(HttpClient client, IConfiguration configuration, ILogger logger, string feature, int defaultMaxTokens)
        {
            _client = client;
            _logger = logger;
            _feature = feature;
            var section = configuration.GetSection(feature);
            _apiKey = new[]
            {
                configuration["OPENAI_API_KEY"] ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY"),
                section["OpenAIApiKey"],
                configuration["NutritionEstimation:OpenAIApiKey"],
                configuration["AIImageGeneration:OpenAIApiKey"]
            }.FirstOrDefault(key => !string.IsNullOrWhiteSpace(key))?.Trim();
            _endpoint = section["OpenAIEndpoint"] ?? "https://api.openai.com/v1/chat/completions";
            Model = string.IsNullOrWhiteSpace(section["OpenAIModel"]) ? "gpt-6-luna" : section["OpenAIModel"].Trim();
            _maxTokens = int.TryParse(section["OpenAIMaxTokens"], out var limit) && limit is > 0 and <= 16384
                ? limit : defaultMaxTokens;
        }

        public async Task<(T Value, string ErrorCode)> CompleteAsync<T>(
            string system, object content, Dictionary<string, object> fields) where T : class
        {
            var body = new Dictionary<string, object>
            {
                ["model"] = Model,
                ["max_completion_tokens"] = _maxTokens,
                ["response_format"] = new
                {
                    type = "json_schema",
                    json_schema = new { name = _feature, strict = true, schema = ChatSchema.Object(fields) }
                },
                ["messages"] = new object[]
                {
                    new { role = "system", content = system },
                    new { role = "user", content }
                }
            };
            if (Model.StartsWith("gpt-6-", StringComparison.OrdinalIgnoreCase))
                body["reasoning_effort"] = "none";

            // A timeout can follow a billable completion. Never replay a user operation automatically.
            using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            request.Content = JsonContent.Create(body);
            using var response = await _client.SendAsync(request);
            var json = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("OpenAI {Feature} ({Model}) returned HTTP {StatusCode}", _feature, Model, (int)response.StatusCode);
                return (null, ErrorCode(json, response.StatusCode));
            }

            using var envelope = JsonDocument.Parse(json);
            var root = envelope.RootElement;
            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                usage.TryGetProperty("prompt_tokens_details", out var prompt);
                usage.TryGetProperty("completion_tokens_details", out var completion);
                _logger.LogInformation("OpenAI {Feature} ({Model}) tokens: {Input} input, {Cached} cached, {Output} output, {Reasoning} reasoning, {CacheWrites} cache writes",
                    _feature, Model, Tokens(usage, "prompt_tokens"), Tokens(prompt, "cached_tokens"),
                    Tokens(usage, "completion_tokens"), Tokens(completion, "reasoning_tokens"), Tokens(prompt, "cache_write_tokens"));
            }

            if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
                throw new JsonException("Missing completion.");

            var choice = choices[0];
            var message = choice.GetProperty("message");
            var finish = choice.GetProperty("finish_reason").GetString();
            var refused = message.TryGetProperty("refusal", out var refusal) && refusal.ValueKind != JsonValueKind.Null;
            if (finish != "stop" || refused)
            {
                _logger.LogWarning("OpenAI {Feature} ({Model}) response rejected. Truncated={Truncated}, Refused={Refused}",
                    _feature, Model, finish == "length", refused);
                throw new JsonException("Incomplete or refused completion.");
            }

            using var output = JsonDocument.Parse(message.GetProperty("content").GetString() ?? "");
            var result = output.RootElement;
            if (result.ValueKind != JsonValueKind.Object || fields.Keys.Any(key => !result.TryGetProperty(key, out _)) ||
                result.EnumerateObject().Any(property => !fields.ContainsKey(property.Name)))
                throw new JsonException("Unexpected completion fields.");

            return (result.Deserialize<T>(OutputOptions), null);
        }

        private static int Tokens(JsonElement item, string key) =>
            item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var count) ? count : 0;

        private static string ErrorCode(string body, HttpStatusCode status)
        {
            try
            {
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
                {
                    foreach (var key in new[] { "code", "type" })
                    {
                        if (error.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String &&
                            value.GetString() is { Length: > 0 and <= 80 } code && code.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
                            return code;
                    }
                }
            }
            catch (JsonException) { }
            return status == HttpStatusCode.TooManyRequests ? "rate_limit_exceeded" : "provider_error";
        }
    }

    internal static class ChatSchema
    {
        public static readonly object Text = new { type = "string" };
        public static readonly object Number = new { type = "number", minimum = 0 };
        public static readonly object NullableNumber = new { type = new[] { "number", "null" }, minimum = 0 };
        public static readonly object NullableInteger = new { type = new[] { "integer", "null" }, minimum = 0 };

        public static object Object(Dictionary<string, object> properties) => new
        {
            type = "object",
            properties,
            required = properties.Keys,
            additionalProperties = false
        };

        public static object Array(object items) => new { type = "array", items };
        public static object Units(string[] units) => new { type = "string", @enum = units };
    }
}
