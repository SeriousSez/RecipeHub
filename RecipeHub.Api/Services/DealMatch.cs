using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RecipeHub.Api.Services;

public static class DealMatch
{
    // Match whole product names, not an ingredient mentioned in a description.
    private record Rule(string Query, string Inputs, string Product, string Exclude = null);
    private static readonly Rule[] Rules = {
        new("kyllingebryst", "chicken breasts?|chicken (breast )?fillets?|kyllingebryst(er|filet(ter)?)?", "kyllingebryst(er|filet(ter)?)?|chicken breasts?|brystfilet af kylling", "pålæg|strimler|stegt|grill|røget|mariner|paneret|sliced|stuffed|topping|tern"),
        new("hakket oksekød", "(lean )?(minced beef|ground beef|beef mince)|(?:magert )?hakket oksekød", "hakket oksekød|minced beef|ground beef", "burger|grise|med grønt"),
        new("æg", "eggs?|æg", "æg|frilandsæg|skrabeæg|eggs?", "vagtel|spejle|dino|sukker|påske|marcipan|æggeblomme"),
        new("kartofler", "potato(es)?|kartoffel|kartofler", "(baby|bage|asparges)?kartofler|potatoes", "fløde|sauce|salat|pommes|kylling|med |m |and |mos"),
        new("hytteost", "cottage cheese|hytteost", "hytteost|cottage cheese"),
        new("skyr", "(plain )?skyr( naturel)?", "skyr", "drik|bluberry|blueberry|vanil|strawber|hindbær|jordbær|mango|dessert|citron|passion|karamel|cherry|pære|banan|peach"),
        new("mælk", "milk|mælk|cow s milk", "(let|mini|skummet|sød)?mælk|milk", "med mælk|pulver|kakao|kaffe|choco|creme|barista|mælke|shake|1/4|condensed|almond|oat |coconut"),
        new("havregryn", "(rolled |breakfast )?oats?|havregryn", "havregryn|solgryn|oats", "grød|müsli|granola|bar |crunch"),
        new("rugbrød", "rye bread|rugbrød", @"\p{L}*rugbrød|rye bread", "chips|boller|knæk"),
        new("bananer", "bananas?|banan(er)?", "banan(er)?|bananas?", "protein|scoop|bites|smoothie|juice|tørret|mos|pure|skyr|yoghurt|is |chips|slik|pære|kiwi|choko"),
        new("æbler", "apples?|æble(r)?", "æbler?|apples?", "juice|saft|drik|most|mos|tørret|grød|smoothie|cider|is |pære|yoghurt"),
        new("grøntsagsblanding", "(mixed )?(vegetables|veggies|grøntsager)|grøntsags(blanding|mix)", "grøntsags(blanding|mix)|grøntsager|mixed vegetables", "antipasto|sauce|suppe|kylling"),
        new("kikærter", "chick ?peas?|garbanzo beans?|kikærter?", "kikærter|chickpeas", "fusilli|pasta|risted|mel |hummus|salat|chips|spirer"),
        new("kidneybønner", "(red |røde )?kidney ?(beans?|bønner?)", "kidney ?(beans|bønner)", "sauce|chili|salat"),
        new("ris", "(white |dry )?rice|ris", "(basmati|jasmin|sushi)?ris|rice", "grød|sauce|nudl|risotto|stegt|dessert|kage|meal|kylling"),
        new("brune ris", "brown rice|brune ris|fuldkornsris", "brune ris|fuldkornsris"),
        new("pasta", "(dry )?pasta|macaroni", "pasta|penne|fusilli|spaghetti", "tortell|raviol|sauce|sovs|salat|kikært|fyldt|frisk|lasagn|kylling|tand|med |pesto"),
        new("spinat", "(chopped |hakket )?(spinach|spinat)", "spinat|spinach", "fløde|tærte|pasta"),
        new("bulgur", "(dry )?bulgur", "bulgur", "salat"),
        new("hakkede tomater", "chopped tomatoes|hakkede tomater", "hakkede tomater")
    };

    private static string Clean(string s) => Regex.Replace((s ?? "").ToLowerInvariant().Replace("kyllinge-bryst", "kyllingebryst"),
        @"[^\p{L}\d%/]+", " ").Trim();
    private static string Base(string s) => Regex.Replace(Clean(s), @"\b(fresh|frozen|canned|tinned|drained|frisk[e]?|frosne|frossen|på dåse|drænet|dåse)\b *", "").Trim();
    private static Rule Resolve(string s)
    {
        var term = Base(s);
        return Rules.FirstOrDefault(r => Regex.IsMatch(term, "^(" + r.Inputs + ")$"));
    }
    public static string Query(string name) => Resolve(name)?.Query ?? Base(name);
    // The short substring æg also matches pålæg and thousands of unrelated rows.
    public static string CatalogueQuery(string term) => term == "æg" ? "frilandsæg" : term;
    public static string Chain(string name) => Clean(name).Replace("coop 365discount", "365discount").Replace(" ", "");

    public static int? Bundle(string terms, decimal price)
    {
        var m = Regex.Match(terms, @"\b(\d{1,2})\s*(?:stk\.?\s*)?(?:for|til)\s*(\d+(?:[.,]\d{1,2})?)\b", RegexOptions.IgnoreCase);
        if (!m.Success || !decimal.TryParse(m.Groups[2].Value.Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out var advertised) || advertised != price) return null;
        var count = int.Parse(m.Groups[1].Value);
        return count >= 2 ? count : null;
    }

    public static bool Forbidden(string text, IEnumerable<string> avoid)
    {
        var normalized = Clean(text);
        return avoid.Any(a => Clean(a) switch {
            "pork" or "svinekød" => Regex.IsMatch(normalized, @"pork|svine|gris|skinke|bacon|flæsk|ham\b|prosciutto|salami|medister|pepperoni|pølse"),
            "fish" or "fisk" => Regex.IsMatch(normalized, @"fisk|fish|salmon|laks|tuna|\btun\b|torsk|\bcod\b|sild|herring|makrel|mackerel|ansjos|anchov|reje|shrimp|prawn|seafood|skaldyr"),
            "dairy" or "mejeri" => Regex.IsMatch(normalized, @"milk|cheese|skyr|cream|butter|mælk|\bost\b|hytteost|smør|fløde|yogh?urt"),
            "vegetarian" or "vegetar" => Forbidden(normalized, new[] { "pork", "fish" }) ||
                Regex.IsMatch(normalized, "chicken|kylling|beef|okse|lamb|lammekød|turkey|kalkun|gelatine|gelatin"),
            _ => normalized.Contains(Clean(a), StringComparison.Ordinal)
        });
    }

    public static string Quality(string name, string title, string category, string details, IEnumerable<string> avoid)
    {
        var rule = Resolve(name);
        var product = Clean(title);
        var context = Clean($"{title} {category} {details}");
        var request = Clean(name);
        if (rule?.Query == "kyllingebryst" && Regex.IsMatch(context, "pålæg|mejeri|3 stjernet|marineret|røget|stegt|skiver|smag")) return null;
        if (rule?.Query == "bananer" && Regex.IsMatch(context, "sukkerlage|choco|jordbæris|flødeis|slik|konfekt|it s bananas")) return null;
        if (rule?.Query == "pasta" && Regex.IsMatch(product, "bulgur|chicken|færdigret|soup|sauce|kylling")) return null;
        if (rule?.Query == "skyr" && Regex.IsMatch(product, "blåbær|jordb|appelsin")) return null;
        if (rule?.Query == "kartofler" && product.Contains("brunede")) return null;
        if (product.Length == 0 || Forbidden($"{name} {title} {details}", avoid) ||
            Regex.IsMatch(Clean(category), "legetøj|dyrenes|hushold|slik|kosttilskud|kiosk|personlig|kosmetik|elektronik|chokolade|drikkevarer") ||
            Regex.IsMatch(product, @"smag|flavou?r|chips|slik|suppe|soup|bouillon|snack|chokolade|chocolate|noodles|nudler|kattemad|hundefoder|hundesnack|pizza|sandwich|kage|cookie|kiks|biscuit|pulver|shampoo|creme|sæbe|marcipan|legetøj|blanding 95") ||
            rule?.Exclude != null && Regex.IsMatch(product, rule.Exclude)) return null;
        if (!Regex.IsMatch(product, @"\b(" + (rule?.Product ?? Regex.Escape(Base(name))) + @")\b")) return null;
        if (Regex.IsMatch(product, @"\b(eller|or|mix and match)\b|\d+/\d+") ||
            Regex.IsMatch(title, @"\d\s*[-–]\s*\d+\s*(kg|g|l|ml|stk)\b", RegexOptions.IgnoreCase))
            return "uncertain";
        if (rule?.Query == "hakket oksekød" && Regex.IsMatch(request, "lean|magert"))
        {
            var fat = Regex.Match(product, @"(\d+)\s*%");
            if (!fat.Success) return "uncertain";
            if (!int.TryParse(fat.Groups[1].Value, out var upper) || upper > 10) return null;
        }
        var frozen = Regex.IsMatch(context, "frost|frossen|frosne|frozen|dybfros");
        var canned = Regex.IsMatch(context, "dåse|konserves|i lage|canned|tinned|drænet");
        if (Regex.IsMatch(request, "frozen|frosne|frossen") && !frozen)
            return Regex.IsMatch(context, @"\b(frisk|friske|fresh|frugt og grønt)\b") ? "alternative" : "uncertain";
        if (Regex.IsMatch(request, @"\bdry\b") && (canned || frozen || Regex.IsMatch(context, "kogt|tilberedt|færdigret"))) return null;
        if (Regex.IsMatch(request, "canned|tinned|dåse") && !canned) return "uncertain";
        if (frozen && !Regex.IsMatch(request, "frozen|frosne|frossen") ||
            canned && !Regex.IsMatch(request, "dåse|canned|tinned") || product.Contains("sushi ris") ||
            product.Contains("halve kartofler")) return "alternative";
        return rule != null || product == request ? "exact" : "uncertain";
    }
}
