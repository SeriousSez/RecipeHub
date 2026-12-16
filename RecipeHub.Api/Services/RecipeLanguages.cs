using System.Globalization;

namespace RecipeHub.Api.Services
{
    internal static class RecipeLanguages
    {
        public static readonly string[] Supported = { "Danish", "English", "Estonian", "Turkish" };

        public static CultureInfo Culture(string language) => CultureInfo.GetCultureInfo(Normalize(language) switch
        {
            "Danish" => "da-DK",
            "Estonian" => "et-EE",
            "Turkish" => "tr-TR",
            _ => "en-US"
        });

        public static string Normalize(string language) => language?.Trim().ToLowerInvariant().Split('-', '_')[0] switch
        {
            "da" or "danish" => "Danish",
            "et" or "estonian" => "Estonian",
            "tr" or "turkish" => "Turkish",
            _ => "English"
        };
    }
}
