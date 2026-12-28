using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace RecipeHub.Api.Services;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record SiteStyle(string Background, string Ink, string Accent, string HeadingFont, string BodyFont,
    string Scale, string Width, string Space, string Cards, string Ratio, string Radius, string Buttons, string Header);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record SiteLink(string Label, string Url);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record SiteBlock(Guid Id, string Kind, string Heading = "", string Body = "", string Subtitle = "",
    string Interests = "", string Align = "left", string Layout = "", string Position = "center",
    string Background = "", string Size = "medium", Guid? PhotoId = null, string Alt = "",
    SiteLink[] Links = null, Guid[] RecipeIds = null, Guid[] BookIds = null,
    string Source = "", int Columns = 3, bool Hidden = false);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record SiteDocument(int SchemaVersion, string Title, SiteStyle Style, SiteBlock[] Blocks)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
        { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    public static SiteDocument Read(string json) => JsonSerializer.Deserialize<SiteDocument>(json, Options);
    public string Write() => JsonSerializer.Serialize(this, Options);
    public Guid[] Photos() => Blocks.Where(b => b.PhotoId.HasValue).Select(b => b.PhotoId.Value).Distinct().ToArray();

    private static bool Text(string value, int length) => value != null && value.Length <= length &&
        !value.Any(ch => ch is '<' or '>' || (char.IsControl(ch) && ch is not ('\n' or '\r' or '\t')));
    private static bool Color(string value) => value is { Length: 7 } && Regex.IsMatch(value, "^#[a-fA-F0-9]{6}$");
    private static bool Font(string value) => value is "classic" or "modern" or "humanist" or "literary" or "mono";
    private static bool Size(string value) => value is "small" or "medium" or "large";
    private static bool Link(SiteLink link) =>
        link != null && Text(link.Label, 60) && Text(link.Url, 500) &&
        !link.Url.Any(c => char.IsWhiteSpace(c) || c == '\\') &&
        (link.Url is "" or "#recipes" or "#books" or "#about" ||
         (Uri.TryCreate(link.Url, UriKind.Absolute, out var u) && u.Scheme == "https" &&
          u.UserInfo.Length == 0 && u.HostNameType == UriHostNameType.Dns && u.Host.Contains('.') &&
          u.IsWellFormedOriginalString()));

    private static bool Ids(Guid[] ids, int max) => ids == null ||
        ids.Length <= max && !ids.Contains(Guid.Empty) && ids.Distinct().Count() == ids.Length;

    private static bool ValidBlock(SiteBlock b, bool publish)
    {
        if (b == null || b.Id == Guid.Empty || !Text(b.Heading, 140) || !Text(b.Body, 4000) ||
            !Text(b.Subtitle, 180) || !Text(b.Interests, 300) || !Text(b.Alt, 240) ||
            b.Align is not ("left" or "center" or "right") || b.Position is not ("top" or "center" or "bottom" or "left" or "right") ||
            !Size(b.Size) || (b.Background != "" && !Color(b.Background)) ||
            b.Columns is < 1 or > 4 || b.PhotoId == Guid.Empty ||
            (b.PhotoId.HasValue && b.Kind is not ("hero" or "image" or "about")) ||
            !Ids(b.RecipeIds, b.Kind switch { "recipes" => 24, "featured" => 1, _ => 0 }) ||
            !Ids(b.BookIds, b.Kind switch { "books" => 250, "recipes" => 1, _ => 0 })) return false;

        if (b.Kind is not ("recipes" or "books") && b.Source != "") return false;
        if (b.Links != null && (b.Links.Length > (b.Kind switch { "hero" => 2, "about" => 6, _ => 0 }) ||
            !b.Links.All(Link) || (publish && !b.Hidden && b.Links.Any(l =>
                string.IsNullOrWhiteSpace(l.Label) || l.Url.Length == 0)))) return false;
        return b.Kind switch
        {
            "hero" => b.Layout is "full" or "split" or "centered" or "arch",
            "recipes" => b.Source is "manual" or "latest" or "collection" && (b.Layout is "grid" or "list"),
            "books" => b.Source is "manual" or "shelf" && (b.Layout is "grid" or "editorial"),
            "featured" => b.Layout is "left" or "right" or "centered",
            "text" or "about" or "image" => b.Layout == "",
            "divider" => b.Layout is "line" or "blank",
            _ => false
        };
    }

    public bool Valid(bool publish = false) =>
        SchemaVersion == 1 && Text(Title, 100) && (!publish || !string.IsNullOrWhiteSpace(Title)) &&
        Style is { } s && Color(s.Background) && Color(s.Ink) && Color(s.Accent) &&
        Font(s.HeadingFont) && Font(s.BodyFont) && Size(s.Scale) && Size(s.Space) && Size(s.Radius) &&
        s.Width is "narrow" or "standard" or "wide" && s.Cards is "plain" or "paper" or "ruled" &&
        s.Ratio is "landscape" or "square" or "portrait" && s.Buttons is "solid" or "outline" or "link" &&
        s.Header is "inline" or "stacked" or "compact" && Blocks is { Length: <= 32 } &&
        Blocks.All(b => ValidBlock(b, publish)) && Blocks.Select(b => b.Id).Distinct().Count() == Blocks.Length &&
        Blocks.Sum(b => b.BookIds?.Length ?? 0) <= 500 && Blocks.Sum(b => b.RecipeIds?.Length ?? 0) <= 200 &&
        Blocks.Count(b => b.Kind == "recipes" && b.Source == "collection") <= 6 &&
        (!publish || Blocks.Any(b => !b.Hidden && b.Kind != "divider")) &&
        JsonSerializer.SerializeToUtf8Bytes(this, Options).Length <= 131072;
}
