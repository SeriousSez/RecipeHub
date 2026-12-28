# Website and rendering contracts

[Owner review](../../RECIPEHUB-PROFILE2.md) · [Schema](../../RecipeHub.Api/Services/SiteDocument.cs) · [Resolver](../../RecipeHub.Api/Services/SiteReader.cs) · [Controller](../../RecipeHub.Api/Controllers/SitesController.cs) · [Angular renderer](../../RecipeHub/src/app/studio/site-page.component.html)

## Document and publication

The database keeps one aggregate per cook. Existing v1 snapshots remain readable. The editor wraps the former block list in a single homepage when opened. The first save writes v2 to the draft only. A visible account without a publication continues to use the legacy profile. The profile visibility setting governs the whole website, its photos, metadata and sitemap.

A v2 document contains `schemaVersion`, the shared `title`, `style`, `settings`, `homeId`, ordered `pages`, ordered `navigation` and an empty top-level `blocks` array. The active editor page is UI state. Each page has an immutable-in-editor GUID, an independent list of section GUIDs, title, slug, publication flag, navigation visibility, optional sharing title, description, photo ID and no-index preference. Duplicating a page gives it and every block new IDs. Removing a page or block also removes its associated internal links in the editor.

- **Bounds** permit 16 pages, 32 blocks per page, 160 across the site, 48 navigation items, six shared social links, 24 photographs per gallery and 384 KiB canonical JSON. The HTTP envelope allows 768 KiB. Whole-document recipe and cookbook reference limits remain 200 and 500. The latest source resolves twelve cards, a collection source up to 24.
- **Navigation** uses internal IDs and optional one-level group membership. Groups cannot contain other groups. Hidden entries, hidden pages, hidden sections, unpublished page targets, non-public cookbooks and empty dropdowns are omitted from public menus. A page hidden from navigation is still addressable. Mark it private by excluding it from publication. Removing a group in Studio promotes the former children to the top level.
- **Routing** preserves `/@handle`, `/profile/handle`, `/@handle/collections` and `/@handle/collections/:slug`. Custom pages use `/@handle/:slug`. Slugs are unique per site, up to 64 lowercase ASCII letters, numbers and single separating hyphens. The schema and editor reject reserved application and collection paths. Up to 64 past slugs resolve directly to live page IDs. Reuse, deletion and unpublishing retire an alias. Angular replaces stale paths with the canonical URL. An origin HTTP 301 is outside this implementation.
- **Atomicity** uses the existing authenticated subject, owner row lock, EF concurrency token and one relational transaction. Every write checks the submitted version. Publication changes the draft, live snapshot, aliases, previous slot, timestamp and bounded history together. A stale write returns 409. [History](../../RecipeHub.Api/Services/SiteHistory.cs) retains the current and previous slots plus eight older entries. Existing undated snapshots keep an unknown date. New timestamps use UTC. Restore changes only the draft and its concurrency token.
- **Local recovery** writes draft JSON, active page ID, base version and time on edits under an account and editor-specific localStorage key. The newest local copy is offered after a reload or closure. A successful save clears that editor’s pending copy. A stale base requires explicit confirmation to replace the server draft. There is no automatic merge. Logout disposes requests and object URLs. Recovery persists for that account on the same browser profile. Browser storage is unencrypted, subject to quota and accessible to same-origin code or someone with access to the browser profile. Export includes references without image bytes.

## Endpoints

The `/sites` controller defaults to bearer authentication and no-store. It derives ownership from the signed-in account. JSON input rejects unknown document properties. The five anonymous GET routes are explicitly included in the security regression suite.

| Route | Contract |
| --- | --- |
| GET `/sites/draft` | Owner, visibility, draft, current token, publication IDs and timestamped history. |
| POST `/sites/preview?pageId=…` | Validate the submitted website and privately resolve one page, including a draft page. |
| PUT `/sites/draft` or POST `/sites/publish` | Submit `{version,document}`. A duplicate of the current publication keeps the same publication ID. |
| GET `/sites/history/{id}` | Raw edition for this owner only. Preview through the normal private resolver. |
| POST `/sites/restore/{revision}?version=…` | A retained GUID, `published` or `previous`. A missing edition returns 404. |
| GET or POST `/sites/photos` | List owner photo metadata, byte usage and reference sources, or upload `{photo}` containing base64. |
| GET, PUT or DELETE `/sites/photos/{id}` | Authenticated normalized JPEG, metadata update or guarded removal. A retained asset returns 409. Foreign IDs return 404. |
| GET `/sites/public/{username}?slug=…` | Anonymous single-page projection. A legacy root returns 204. Unavailable pages and profiles return 404. |
| GET `/sites/public/{username}/photos/{id}` | Anonymous JPEG only for a currently visible reference. The byte query rechecks the publication version and owner. |
| GET `/sites/public/{username}/books/{id}` | Anonymous cover only for a visible profile and its currently public cookbook. |
| GET `/sites/share/{username}?slug=…` | Anonymous encoded HTML with a canonical destination, title, description, robots and Open Graph fields from the same resolver. |
| GET `/sites/sitemap.xml` | Anonymous canonical URLs for indexed, published, navigation-visible pages of visible profiles. |
| GET `/recipe/visibility` | Authenticated creator’s public and private recipe titles and states. |
| GET or PUT `/recipe/visibility/{id}` | Creator-only detail or a JSON boolean for public status. Foreign or missing IDs return 404. |

## Renderer and privacy

The public resolver reads only the current publication and alias data. The resulting `SiteView` carries a flattened `document.blocks` for one page, owner handle, filtered menu, page metadata, and current recipe and cookbook dictionaries keyed by section ID. Pages, raw navigation, selection IDs and hidden content are stripped. The projection is output-only. A recipe’s title, creator, available translation and photo remain live. The website search and category blocks work on up to 120 recent public recipes by that creator. Manual selections may credit other cooks. Dynamic blocks with no matches disappear from the public body. English and Danish use stored translations where available. Creator-written text and custom labels remain as written.

The shared component keeps PROFILE1 styles and uses vetted type stacks, preset layouts, numeric crop coordinates and six-digit colours. The contrast hints compare ink and accent against the page colour and ink against section colours. Text over photographs still needs manual review. Photos are cropped non-destructively with CSS object-fit and focal percentages. Carousels use native scroll snapping, buttons, keyboard focus and reduced-motion behaviour. Cooking videos accept only exact HTTPS YouTube watch or short links with 11-character IDs and numeric Vimeo links. No third-party frame loads before an explicit action. Angular constructs a fixed youtube-nocookie or Vimeo DNT player URL from a second validation pass. Video provider access can still reveal an IP address. No user-authored HTML, scripts, iframe code or CSS are evaluated.

[Media](../../RecipeHub.Api/Controllers/SitesController.Media.cs) no longer expires unused uploads automatically. Deletion obtains the same owner lock as document writes and traverses the server draft, live snapshot and all retained revisions, including unpublished pages, hidden blocks, gallery entries, logos and sharing images. The editor also blocks deletion for its current unsaved references. Other devices’ unsaved local copies cannot reserve server assets. Library alt text and captions are copied at insertion. A later library edit cannot silently rewrite a retained publication.

Recipe withdrawal changes the existing `PrivateRecipes` marker. The ownership exception is restricted to the authenticated creator query. A private recipe remains readable from that account's visibility page. Cached recipe responses retain the live marker checks. Recipe images and recipe responses use no-store. Favorites now read through the current EF filters. Saved collection and meal-plan edges survive withdrawal and reappear on republication. The private control does not erase previously downloaded content, authored text or independently uploaded photos. A visitor who already loaded a page must refresh for changes.
