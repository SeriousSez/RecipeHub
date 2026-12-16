using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using RecipeHub.Domain.Responses;

namespace RecipeHub.Api.Services
{
    // Recipe amounts are never model outputs. In prose, keep each number with its unit,
    // including ranges, decimals, mixed fractions and oven temperatures.
    internal static class RecipeMeasurements
    {
        private const string Number = @"(?:\d+\s+\d+/\d+|\d+/\d+|\d+(?:[.,]\d+)?[¼½¾⅓⅔⅛⅜⅝⅞]?|[¼½¾⅓⅔⅛⅜⅝⅞])";
        private const string Quantity = @"(?<![\p{L}\d])[+−-]?" + Number + @"(?:\s*[–—-]\s*" + Number + @")?";
        private static readonly Dictionary<string, string> Units = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string[]> Labels = new();
        private static readonly Regex Measurements;
        private static readonly Regex UnitWords;
        private static readonly Regex Protected = new(@"\[\[([^\[\]]+)\]\]", RegexOptions.Compiled);
        private static readonly Regex Abbreviation = new(@"^(?:(?:\p{L}\.?){1,2}|\p{L}{3}\.|(?:\p{L}\.){3})$", RegexOptions.Compiled);

        static RecipeMeasurements()
        {
            // Singular and plural for English, Danish, Estonian and Turkish, followed by input aliases.
            Add("Teaspoon", "tsp|tsp|tsk.|tsk.|tl|tl|çay kaşığı|çay kaşığı", "teaspoon|teaspoons|teske|teskeer|teelusikas|teelusikat|çay kaşığı");
            Add("Tablespoon", "tbsp|tbsp|spsk.|spsk.|sl|sl|yemek kaşığı|yemek kaşığı", "tablespoon|tablespoons|tbs|spiseske|spiseskeer|supilusikas|supilusikat");
            Add("Clove", "clove|cloves|fed|fed|küüs|küünt|diş|diş", "küüslauguküünt|küüslauguküüs");
            Add("Cup", "cup|cups|kop|kopper|tass|tassi|su bardağı|su bardağı", "bardak");
            Add("Piece", "piece|pieces|stk.|stk.|tk|tk|adet|adet", "pcs|styk|stykker|tükki");
            Add("Pinch or dash", "pinch|pinches|knivspids|knivspidser|näpuotsatäis|näpuotsatäit|tutam|tutam", "dash");
            Add("Minute", "minute|minutes|minut|minutter|minut|minutit|dakika|dakika", "min|mins|dk");
            Add("Hour", "hour|hours|time|timer|tund|tundi|saat|saat", "h|hr|hrs|sa");
            Add("Second", "second|seconds|sekund|sekunder|sekund|sekundit|saniye|saniye", "sec|sek|sn");
            Add("Day", "day|days|dag|dage|päev|päeva|gün|gün", "");
            Add("Gram", "g", "gram|grams|gramm|grammi|gr");
            Add("Kilogram", "kg", "kilo|kilogram|kilograms|kilogrammi");
            Add("Milligram", "mg", "milligram|milligrams");
            Add("Milliliter", "ml", "milliliter|milliliters|millilitres|mililitre|milliliitrit");
            Add("Liter", "l", "liter|litre|liters|litres|liitrit");
            Add("Deciliter", "dl", "deciliter|deciliters");
            Add("Ounce", "oz", "ounce|ounces");
            Add("Pound", "lb", "pounds|pound|lbs");
            Add("Celsius", "°C", "° C|degrees Celsius|grader Celsius|kraadi Celsiuse järgi");
            Add("Fahrenheit", "°F", "° F|degrees Fahrenheit|grader Fahrenheit");
            Add("Degree", "°", "degree|degrees|grader|kraadi|derece");
            Add("Percent", "%", "percent|procent|yüzde|protsenti");
            var unit = string.Join("|", Units.Keys.OrderByDescending(s => s.Length).Select(Regex.Escape));
            const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;
            UnitWords = new Regex(@"(?<!\p{L})(?<unit>" + unit + @")(?!\p{L})", options);
            Measurements = new Regex(@"(?<amount>" + Quantity + @")(?:\s*(?<unit>" + unit + @")(?!\p{L})(?:\.(?=\s+\p{Ll}))?)?", options);
        }

        private static void Add(string key, string forms, string aliases)
        {
            Labels[key] = forms.Split('|');
            foreach (var alias in (forms + "|" + aliases).Split('|', StringSplitOptions.RemoveEmptyEntries))
                Units[alias.TrimEnd('.')] = key;
        }

        private static string Format(Match match, string language)
        {
            var amount = match.Groups["amount"].Value;
            if (!match.Groups["unit"].Success) return amount;
            var forms = Labels[Units[match.Groups["unit"].Value]];
            var offset = language switch { "Danish" => 2, "Estonian" => 4, "Turkish" => 6, _ => 0 };
            var unit = forms.Length == 1 ? forms[0] : forms[offset + (amount == "1" ? 0 : 1)];
            return amount + (unit.StartsWith('°') || unit == "%" ? "" : " ") + unit;
        }

        public static string Protect(string source, string language) =>
            Measurements.Replace(source, m => "[[" + Format(m, language) + "]]");

        public static bool TryRestore(string input, string output, out string restored)
        {
            // Punctuation and apostrophes (for example 220°C'de) may directly follow a
            // measurement. A word across a formatting boundary needs a separator.
            output = Regex.Replace(output, @"(\]\](?:\*\*)?)(?=\p{L})", "$1 ");
            output = Regex.Replace(output, @"(?<=\p{L})(?=(?:\*\*)?\[\[)", " ");
            restored = Protected.Replace(output, "$1");
            // Missing, duplicated, reordered or invented placeholders and unprotected numbers are unsafe.
            return Protected.Matches(input).Select(m => m.Value).SequenceEqual(Protected.Matches(output).Select(m => m.Value))
                && !Regex.IsMatch(Protected.Replace(output, ""), @"[\p{N}°%]|\[\[|\]\]")
                && !Protected.Matches(output).Any(m => {
                    var tail = output[(m.Index + m.Length)..].TrimStart(' ', '*');
                    var extra = UnitWords.Match(tail);
                    return extra.Success && extra.Index == 0 && !UnitWords.IsMatch(Protected.Replace(input, ""));
                })
                && Equivalent(Protected.Replace(input, "$1"), restored);
        }

        public static bool EndsInMeasurement(string run) =>
            Measurements.Matches(run).Any(m => m.Groups["unit"].Success && m.Index + m.Length == run.Length);

        public static bool Equivalent(string source, string translated)
        {
            static IEnumerable<string> Tokens(string text) => Measurements.Matches(text ?? "").Select(m =>
                m.Groups["amount"].Value.Replace(',', '.').Replace('–', '-').Replace('—', '-') + ":" +
                (m.Groups["unit"].Success ? Units[m.Groups["unit"].Value] : ""));
            return Tokens(source).SequenceEqual(Tokens(translated));
        }

        public static bool IsAbbreviation(string value) => Abbreviation.IsMatch(value.Trim());

        public static string[] AlignRuns(string[] source, string translated)
        {
            var matches = Measurements.Matches(translated);
            var result = Enumerable.Repeat("", source.Length).ToArray();
            int position = 0, token = 0;
            for (var i = 0; i < source.Length; i++)
            {
                var count = Measurements.Matches(source[i]).Count;
                if (count == 0 || token + count > matches.Count) continue;
                var first = matches[token].Index;
                if (i > 0) result[i - 1] += translated[position..first];
                var last = matches[token + count - 1];
                var end = last.Index + last.Length;
                result[i] = translated[(i == 0 ? position : first)..end];
                token += count;
                position = end;
            }
            result[^1] += translated[position..];
            return result;
        }

        public static string SafeNote(IngredientResponse ingredient, string candidate)
        {
            var source = ingredient.Description?.Trim();
            if (string.IsNullOrEmpty(source)) return source;
            // Some imports prepend a duplicate quantity to a preparation note. Keep the
            // preparation and let the structured amount scale with the serving selector.
            var prefix = Measurements.Match(source);
            if (prefix.Success && prefix.Index == 0 && prefix.Groups["unit"].Success &&
                Regex.IsMatch(source[prefix.Length..], @"^\s*[,;:]\s*\p{L}"))
            {
                var remainder = Regex.Replace(source[prefix.Length..], @"^\s*[,;:]\s*", "");
                if (candidate == ingredient.Description) candidate = remainder;
                source = remainder;
            }
            if (Units.TryGetValue(source.TrimEnd('.'), out var sourceUnit) &&
                !string.Equals(sourceUnit, ingredient.AmountType, StringComparison.OrdinalIgnoreCase))
                return null; // An isolated contradictory unit has no useful preparation text.
            var measurement = Measurements.Match(source);
            if (measurement.Success && measurement.Value == source.TrimEnd('.') && measurement.Groups["unit"].Success)
            {
                if (!string.Equals(Units[measurement.Groups["unit"].Value], ingredient.AmountType, StringComparison.OrdinalIgnoreCase) ||
                    !decimal.TryParse(measurement.Groups["amount"].Value.Replace(',', '.'), NumberStyles.Number,
                        CultureInfo.InvariantCulture, out var amount) || amount != ingredient.Amount)
                    return null;
            }
            if (IsAbbreviation(source) || string.IsNullOrWhiteSpace(candidate)) return source;
            if (!Equivalent(source, candidate)) return source;
            if (Units.TryGetValue(candidate.Trim().TrimEnd('.'), out var unit) &&
                !string.Equals(ingredient.AmountType, unit, StringComparison.OrdinalIgnoreCase)) return source;
            // Do not infer a measurement from a free-form preparation note.
            var known = UnitWords.Matches(source).Select(m => Units[m.Value]).ToHashSet();
            return UnitWords.Matches(candidate).Any(m => !known.Contains(Units[m.Value])) ? source : candidate;
        }
    }
}
