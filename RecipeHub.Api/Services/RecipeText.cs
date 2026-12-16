using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using RecipeHub.Domain.Responses;

namespace RecipeHub.Api.Services
{
    // The model receives text and read-only note context. IDs, numeric fields and HTML stay on the server.
    internal sealed class RecipeText
    {
        private static readonly Regex Tags = new Regex(@"(<[^>]+>)", RegexOptions.Compiled);
        private readonly RecipeResponse _recipe;
        private readonly string _language;
        public List<object[]> NoteContexts { get; } = new();
        private readonly Dictionary<string, Action<string>> _setters = new();
        private readonly string[] _parts;
        public Dictionary<string, string> Fields { get; } = new();
        public Dictionary<string, string> NewNames { get; } = new(StringComparer.OrdinalIgnoreCase);

        // Require every fragment, including headings, and avoid sending the original markup.
        public object ResponseFormat => new
        {
            type = "json_schema",
            json_schema = new
            {
                name = "recipe_translation",
                strict = true,
                schema = new
                {
                    type = "object",
                    properties = Fields.Keys.ToDictionary(key => key, _ => new { type = "string" }),
                    required = Fields.Keys,
                    additionalProperties = false
                }
            }
        };

        public RecipeText(RecipeResponse recipe, bool sameLanguage, IReadOnlyDictionary<string, string> knownNames, string targetLanguage)
        {
            _recipe = recipe;
            _language = targetLanguage;
            var missing = recipe.Ingredients.Where(i => !string.IsNullOrWhiteSpace(i.Name) && !knownNames.ContainsKey(i.Name.Trim()));
            foreach (var group in missing.GroupBy(i => i.Name.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                Add($"ingredient{Fields.Count}", group.Key, value =>
                {
                    NewNames[group.Key] = value;
                    foreach (var item in group) item.DisplayName = value;
                });
            }

            if (sameLanguage) return;
            Add("title", recipe.Title, value => recipe.Title = value);
            Add("description", recipe.Description, value => recipe.Description = value);
            Add("portions", recipe.Portions, value => recipe.Portions = value);
            Add("caption", recipe.Image?.Caption, value => recipe.Image.Caption = value);
            foreach (var group in recipe.Ingredients.GroupBy(i => i.Group))
                Add($"group{Fields.Count}", group.Key, value =>
                {
                    foreach (var item in group) item.Group = value;
                });
            foreach (var item in recipe.Ingredients)
            {
                var note = RecipeMeasurements.SafeNote(item, item.Description);
                item.Description = note;
                if (string.IsNullOrWhiteSpace(note) || RecipeMeasurements.IsAbbreviation(note)) continue;
                var key = $"note{Fields.Count}";
                Add(key, note, value =>
                {
                    item.Description = RecipeMeasurements.SafeNote(item, value);
                    if (item.Description != value) recipe.TranslationPartial = true;
                });
                if (Fields.ContainsKey(key))
                    NoteContexts.Add(new object[] { key, item.Name?.Trim(), item.Amount, item.AmountType });
            }
            foreach (var label in recipe.Categories.Concat(recipe.Tags).Distinct())
                Add($"label{Fields.Count}", label, value => (recipe.TaxonomyLabels ??= new())[label] = value);

            if (string.IsNullOrWhiteSpace(recipe.Instructions)) return;
            _parts = Tags.Split(recipe.Instructions);
            // A sentence can start outside <strong>, contain an emphasized amount and
            // finish in another span. Give the translator a complete sentence so languages
            // with different word order can move the verb without repeating a quantity.
            foreach (var indices in TextBlocks(_parts))
            {
                var runs = indices.Where(i => _parts[i].Length > 0).ToArray();
                if (runs.Length == 0) continue;
                var text = runs.Select(i => WebUtility.HtmlDecode(_parts[i])).ToArray();
                if (runs.Length > 1 && text.Any(t => t.Any(char.IsNumber)) &&
                    text.All(t => !t.Contains("**")))
                {
                    AddBlock(runs, text);
                    continue;
                }
                foreach (var index in runs)
                {
                    var run = WebUtility.HtmlDecode(_parts[index]);
                    var start = run.Length - run.TrimStart().Length;
                    var end = run.TrimEnd().Length;
                    Add($"step{index / 2}", run, value =>
                        _parts[index] = WebUtility.HtmlEncode(run[..start] + value + run[end..]));
                }
            }
        }

        private static IEnumerable<int[]> TextBlocks(string[] parts)
        {
            var indices = new List<int>();
            for (int i = 0; i < parts.Length; i += 2)
            {
                indices.Add(i);
                if (i + 1 < parts.Length && Regex.IsMatch(parts[i + 1],
                    @"^</?(?:span|strong|em|b|i|u|mark|small|sup|sub)\b", RegexOptions.IgnoreCase)) continue;
                yield return indices.ToArray();
                indices.Clear();
            }
        }

        private void AddBlock(int[] runs, string[] text)
        {
            // Alternating plain/emphasized runs, including punctuation. Tags and their
            // attributes never enter the prompt. Keep whitespace from the complete sentence.
            var input = string.Join("**", text);
            var original = string.Concat(text);
            // Formatting can split the number from the unit. Protect them together,
            // then use their positions to restore the original HTML structure.
            if (!RecipeMeasurements.Equivalent(original, input)) input = original;
            Add($"step{runs[0] / 2}", input, value =>
            {
                var segments = value.Split("**");
                var joined = string.Concat(segments);
                if (!RecipeMeasurements.Equivalent(original, joined))
                {
                    _recipe.TranslationPartial = true;
                    return;
                }
                if (segments.Length != runs.Length)
                {
                    // A missing emphasis marker must never drop words. Anchor formatting
                    // on the protected quantities when the provider omits the separators.
                    segments = RecipeMeasurements.AlignRuns(text, joined);
                }
                for (var i = 0; i < runs.Length; i++)
                    _parts[runs[i]] = WebUtility.HtmlEncode(segments[i]);
            });
        }

        private void Add(string key, string text, Action<string> setter)
        {
            if (string.IsNullOrWhiteSpace(text) || !text.Any(char.IsLetter)) return;
            Fields.Add(key, RecipeMeasurements.Protect(text.Trim(), _language));
            _setters.Add(key, setter);
        }

        public static string SafeStoredInstructions(string original, string translated, RecipeResponse result)
        {
            if (string.IsNullOrEmpty(original) || string.IsNullOrEmpty(translated)) return original;
            var source = Tags.Split(original);
            var display = Tags.Split(translated);
            if (source.Length != display.Length)
            {
                result.TranslationPartial = true;
                return original;
            }
            for (var i = 1; i < source.Length; i += 2) display[i] = source[i];
            foreach (var block in TextBlocks(source))
            {
                string Sentence(string[] parts) => WebUtility.HtmlDecode(string.Concat(block.Select(i => parts[i])));
                if (RecipeMeasurements.Equivalent(Sentence(source), Sentence(display))) continue;
                // Older translations handled spans independently. Repair a lost word
                // boundary only if every original measurement then matches.
                var previous = "";
                foreach (var index in block)
                {
                    if (display[index].Length == 0) continue;
                    var current = WebUtility.HtmlDecode(display[index]);
                    if (char.IsLetter(current[0]) && RecipeMeasurements.EndsInMeasurement(previous))
                        display[index] = " " + display[index];
                    previous = current;
                }
                if (RecipeMeasurements.Equivalent(Sentence(source), Sentence(display))) continue;
                foreach (var index in block) display[index] = source[index];
                result.TranslationPartial = true;
            }
            return string.Concat(display);
        }

        public bool TryApply(string content)
        {
            var translated = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(content);
            if (translated == null || translated.Keys.Any(key => !Fields.ContainsKey(key))) return false;
            var valid = new Dictionary<string, string>();
            foreach (var (key, input) in Fields)
            {
                if (!translated.TryGetValue(key, out var item) || item.ValueKind != JsonValueKind.String) continue;
                var value = item.GetString()?.Trim();
                if (string.IsNullOrEmpty(value) || Tags.IsMatch(value) ||
                    !RecipeMeasurements.TryRestore(input, value, out var restored)) continue;
                valid[key] = restored;
            }

            // Reject an invalid envelope or absent title. A damaged optional field keeps its
            // original value so one bad note or step never forces a second full request.
            if (valid.Count == 0 || (Fields.ContainsKey("title") && !valid.ContainsKey("title"))) return false;
            if (Fields.Any(f => f.Key.StartsWith("step") && f.Value.Length > 10) &&
                Fields.All(f => translated.TryGetValue(f.Key, out var v) && v.ToString() == f.Value)) return false;

            _recipe.TranslationPartial = valid.Count != Fields.Count;
            foreach (var (key, value) in valid) _setters[key](value);
            if (_parts != null) _recipe.Instructions = string.Concat(_parts);
            return true;
        }
    }
}
