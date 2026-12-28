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
    string Source = "", int Columns = 3, bool Hidden = false, GalleryPhoto[] Images = null,
    string Video = "", int? X = null, int? Y = null, string Crop = "auto");

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record GalleryPhoto(Guid PhotoId, string Alt = "", string Caption = "", int X = 50, int Y = 50, string Crop = "auto");

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record WebPage(Guid Id, string Title, string Slug, SiteBlock[] Blocks, bool Published = false,
    bool Hidden = false, string Description = "", string MetaTitle = "", bool NoIndex = false, Guid? ShareId = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record MenuItem(Guid Id, string Kind, string Label, Guid? PageId = null, Guid? SectionId = null,
    Guid? BookId = null, string Url = "", bool Hidden = false, Guid? ParentId = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record SiteSettings(Guid? LogoId = null, string Align = "center", bool Sticky = false,
    string Footer = "inline", string FooterText = "", SiteLink[] Social = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record SiteDocument(int SchemaVersion, string Title, SiteStyle Style, SiteBlock[] Blocks,
    WebPage[] Pages = null, Guid? HomeId = null, MenuItem[] Navigation = null, SiteSettings Settings = null)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
        { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    public static SiteDocument Read(string json) => JsonSerializer.Deserialize<SiteDocument>(json, Options);
    public string Write() => JsonSerializer.Serialize(this, Options);
    public IEnumerable<WebPage> AllPages() => Pages ?? new[] { new WebPage(Guid.Empty, Title, "", Blocks, true) };
    public IEnumerable<WebPage> Live() => AllPages().Where(p => p.Published);
    public string Path(WebPage page) => page.Id == HomeId.GetValueOrDefault() ? "" : page.Slug;
    public Guid[] Photos(bool visible = false) => (visible ? Live() : AllPages())
        .SelectMany(p => p.Blocks.Where(b => !visible || !b.Hidden)
            .SelectMany(b => (b.Images ?? Array.Empty<GalleryPhoto>()).Select(i => (Guid?)i.PhotoId).Append(b.PhotoId))
            .Append(p.ShareId)).Append(Settings?.LogoId).Where(id => id.HasValue).Select(id => id.Value).Distinct().ToArray();

    public static bool Text(string value, int length) => value != null && value.Length <= length &&
        !value.Any(ch => ch is '<' or '>' || (char.IsControl(ch) && ch is not ('\n' or '\r' or '\t')));
    private static bool Color(string value) => value is { Length: 7 } && Regex.IsMatch(value, "^#[a-fA-F0-9]{6}$");
    private static bool Font(string value) => value is "classic" or "modern" or "humanist" or "literary" or "mono" or "bookSerif" or "rounded" or "grotesk";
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

    private static bool Crop(string value) => value is "auto" or "square" or "portrait" or "landscape";
    private static bool ValidBlock(SiteBlock b, bool publish)
    {
        if (b == null || b.Id == Guid.Empty || !Text(b.Heading, 140) || !Text(b.Body, 4000) ||
            !Text(b.Subtitle, 180) || !Text(b.Interests, 300) || !Text(b.Alt, 240) ||
            b.Align is not ("left" or "center" or "right") || b.Position is not ("top" or "center" or "bottom" or "left" or "right") ||
            b.X is < 0 or > 100 || b.Y is < 0 or > 100 || !Crop(b.Crop) ||
            b.Video == null || (b.Video != "" && (b.Kind != "video" || b.Video.Length > 90 ||
                !Regex.IsMatch(b.Video, @"\Ahttps://(?:(?:www\.)?youtube\.com/watch\?v=[A-Za-z0-9_-]{11}|youtu\.be/[A-Za-z0-9_-]{11}|vimeo\.com/[0-9]{6,12})\z"))) ||
            b.Images != null && (b.Kind != "gallery" || b.Images.Length > 24 ||
                b.Images.Any(i => i == null || i.PhotoId == Guid.Empty || !Text(i.Alt, 240) || !Text(i.Caption, 500)
                    || i.X is < 0 or > 100 || i.Y is < 0 or > 100 || !Crop(i.Crop))) ||
            !Size(b.Size) || (b.Background != "" && !Color(b.Background)) ||
            b.Columns is < 1 or > 4 || b.PhotoId == Guid.Empty ||
            (b.PhotoId.HasValue && b.Kind is not ("hero" or "image" or "about" or "split")) ||
            !Ids(b.RecipeIds, b.Kind switch { "recipes" => 24, "featured" => 1, _ => 0 }) ||
            !Ids(b.BookIds, b.Kind switch { "books" => 250, "recipes" => 1, _ => 0 })) return false;

        if (b.Kind is not ("recipes" or "books") && b.Source != "") return false;
        if (b.Links != null && (b.Links.Length > (b.Kind switch { "hero" => 2, "about" or "social" => 6, _ => 0 }) ||
            !b.Links.All(Link) || b.Kind == "social" && b.Links.Any(l => l.Url.StartsWith('#')) || (publish && !b.Hidden && b.Links.Any(l =>
                string.IsNullOrWhiteSpace(l.Label) || l.Url.Length == 0)))) return false;
        return b.Kind switch
        {
            "hero" => b.Layout is "full" or "split" or "centered" or "arch",
            "recipes" => b.Source is "manual" or "latest" or "collection" && (b.Layout is "grid" or "list" or "carousel"),
            "books" => b.Source is "manual" or "shelf" && (b.Layout is "grid" or "editorial" or "carousel"),
            "featured" => b.Layout is "left" or "right" or "centered",
            "text" or "about" or "image" => b.Layout == "",
            "quote" or "search" or "categories" or "social" => b.Layout == "",
            "video" => b.Layout == "" && (!publish || b.Hidden || b.Video.Length > 0),
            "gallery" => b.Layout is "grid" or "masonry",
            "split" => b.Layout is "left" or "right",
            "divider" => b.Layout is "line" or "blank",
            _ => false
        };
    }

    public static bool Slug(string value) => value is { Length: > 0 and <= 64 } &&
        Regex.IsMatch(value, @"\A[a-z0-9]+(?:-[a-z0-9]+)*\z") &&
        value is not ("collections" or "photos" or "books" or "api" or "studio" or "profile" or "admin"
            or "account" or "login" or "settings" or "preview" or "draft" or "edit" or "sitemap" or "assets");

    private bool MenuValid(bool publish)
    {
        if (Navigation is not { Length: <= 48 } || Navigation.Any(n => n == null || n.Id == Guid.Empty) ||
            Navigation.Select(n => n.Id).Distinct().Count() != Navigation.Length) return false;
        return Navigation.All(n => Text(n.Label, 60) && (!publish || n.Hidden || !string.IsNullOrWhiteSpace(n.Label)) &&
            (!n.ParentId.HasValue || n.Kind != "group" && Navigation.Any(g => g.Kind == "group" && g.Id == n.ParentId)) &&
            (n.Kind == "external" || n.Url == "") && (n.Kind == "book" || n.BookId == null) &&
            (n.Kind == "page" || n.PageId == null && n.SectionId == null) && n.Kind switch
            {
                "page" => Pages.Any(p => p.Id == n.PageId && (n.SectionId == null || p.Blocks.Any(b => b.Id == n.SectionId))),
                "external" => Link(new(n.Label, n.Url)) && !n.Url.StartsWith('#') && (!publish || n.Hidden || n.Url.Length > 0),
                "book" => n.BookId.HasValue && n.BookId != Guid.Empty,
                "group" => true,
                _ => false
            });
    }

    public bool Valid(bool publish = false)
    {
        if (!Text(Title, 100) || publish && string.IsNullOrWhiteSpace(Title) || Style is not { } s ||
            !Color(s.Background) || !Color(s.Ink) || !Color(s.Accent) ||
            !Font(s.HeadingFont) || !Font(s.BodyFont) || !Size(s.Scale) || !Size(s.Space) || !Size(s.Radius) ||
            s.Width is not ("narrow" or "standard" or "wide") || s.Cards is not ("plain" or "paper" or "ruled") ||
            s.Ratio is not ("landscape" or "square" or "portrait") || s.Buttons is not ("solid" or "outline" or "link") ||
            s.Header is not ("inline" or "stacked" or "compact")) return false;

        if (SchemaVersion == 1)
        {
            if (Pages != null || Navigation != null || Settings != null || HomeId != null) return false;
        }
        else if (SchemaVersion != 2 || Blocks is not { Length: 0 } || Pages is not { Length: > 0 and <= 16 } ||
            Pages.Any(p => p == null || p.Id == Guid.Empty || !Slug(p.Slug) || p.ShareId == Guid.Empty ||
                !Text(p.Title, 100) || !Text(p.MetaTitle, 100) || !Text(p.Description, 300) ||
                publish && p.Published && string.IsNullOrWhiteSpace(p.Title)) ||
            Pages.Select(p => p.Id).Distinct().Count() != Pages.Length ||
            Pages.Select(p => p.Slug).Distinct().Count() != Pages.Length ||
            !Pages.Any(p => p.Id == HomeId && p.Published) ||
            Settings is not { } st || st.LogoId == Guid.Empty || st.Align is not ("left" or "center" or "right") ||
            st.Footer is not ("inline" or "stacked" or "minimal") || !Text(st.FooterText, 500) ||
            st.Social != null && (st.Social.Length > 6 || st.Social.Any(l => !Link(l) || l.Url.StartsWith('#') ||
                publish && (l.Url.Length == 0 || string.IsNullOrWhiteSpace(l.Label))))) return false;

        foreach (var p in AllPages())
        {
            if (p.Blocks is not { Length: <= 32 } || p.Blocks.Any(b => !ValidBlock(b, publish && p.Published)) ||
                publish && p.Published && !p.Blocks.Any(b => !b.Hidden && b.Kind != "divider")) return false;
        }
        var blocks = AllPages().SelectMany(p => p.Blocks).ToArray();
        return (SchemaVersion == 1 || MenuValid(publish)) && blocks.Length <= 160 &&
            blocks.Select(b => b.Id).Distinct().Count() == blocks.Length &&
            blocks.Sum(b => b.BookIds?.Length ?? 0) <= 500 && blocks.Sum(b => b.RecipeIds?.Length ?? 0) <= 200 &&
            blocks.Count(b => b.Kind == "recipes" && b.Source == "collection") <= 6 &&
            JsonSerializer.SerializeToUtf8Bytes(this, Options).Length <= (SchemaVersion == 1 ? 135168 : 393216);
    }
}
