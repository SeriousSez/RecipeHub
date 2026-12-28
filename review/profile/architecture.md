# Studio document and rendering contract

[Review](../../RECIPEHUB-PROFILE1.md) · [Controller](../../RecipeHub.Api/Controllers/SitesController.cs) · [Schema](../../RecipeHub.Api/Services/SiteDocument.cs) · [Resolver](../../RecipeHub.Api/Services/SiteReader.cs) · [Client](../../RecipeHub/src/app/studio/site.service.ts) · [Renderer](../../RecipeHub/src/app/studio/site-page.component.html)

## Trust boundary

`SitesController` requires the existing bearer identity and derives the owner from the validated account subject. The only anonymous actions are the three GETs below. Responses use no-store. There is no owner override, preview URL token or public access to history. The public site query selects the published column. It never loads a draft into the response. A hidden profile and an unknown account both return 404.

| Route relative to API origin | Contract |
| --- | --- |
| GET `/sites/draft` | Owner only. Returns owner handle, visibility, version, document, publication flags and available revision IDs. Before the first save, synthesizes the initial document with stable IDs and an empty GUID version. |
| POST `/sites/preview` | Owner submits a document for private resolution. Uses the public projection rules, without publishing or requiring a visible profile. |
| PUT `/sites/draft` | Accepts `{version,document}`. Replaces only the draft. |
| POST `/sites/publish` | Accepts the same envelope. Atomically saves and publishes the submitted snapshot. A distinct publication advances the previous slot. |
| POST `/sites/restore/{published\|previous}?version=…` | Copies the selected publication to the draft with a fresh concurrency token. Publishing is still explicit. |
| POST `/sites/photos` | Accepts `{photo}` with raw base64. Returns the new owner-scoped photo ID. |
| GET `/sites/photos/{id}` | Owner-only JPEG. The editor uses authenticated fetches and revokes object URLs when disposed. |
| GET `/sites/public/{username}` | Anonymous. 204 for a visible legacy profile, otherwise a resolved view or 404. |
| GET `/sites/public/{username}/photos/{id}` | Anonymous JPEG only if the current, visible published document includes the asset in a visible block. Rechecks the publication ID and owner when reading bytes. |
| GET `/sites/public/{username}/books/{id}` | Anonymous cover only for a currently public book of that visible owner. Direct public and unlisted cookbook links retain COLLECTIONS1 semantics. |

Draft, preview and public reads support `language=Danish` or `language=English`. Validation errors return 400, unauthenticated owner requests return 401, missing assets or unavailable revisions return 404, stale writes return 409 and oversized requests can return 413. The relational writer serializes owner quota checks and edits under the existing owner lock. EF also checks the previous version during updates. Duplicate first writes cannot overwrite a concurrent winner. Every mutation returns a fresh version for subsequent document writes. Uploads have separate IDs and leave the site token unchanged.

## Stored document

The version 1 document has `schemaVersion`, `title`, `style` and an ordered `blocks` array. The server rejects unmapped document, block, style, link and edit properties. The page schema governs every block. The eight kinds are hero, recipes, books, featured, text, about, image and divider. A duplicate receives a new GUID. Ordering, hiding and content changes preserve existing IDs.

| Contract | Limits and behavior |
| --- | --- |
| Site | 100-character title, 32 blocks, 128 KiB canonical JSON. The HTTP envelope is capped at 256 KiB. Publication needs a title and a visible non-divider block. |
| Block | Heading 140, subtitle 180, introduction or body 4,000, interests 300, alternative text 240. Text disallows angle brackets and non-text controls. |
| Style | Six-digit hex colours. Named font stacks, font sizes, widths, spacing, cards, crop ratios, corner radii, buttons and header layouts. Per-block layout, alignment, focal position and size use allowlists. |
| Links | Up to two hero links or six about links. Labels up to 60 and addresses up to 500 characters. Well-formed absolute HTTPS DNS links without credentials, or the section anchors `#recipes`, `#books`, `#about`. Blank link fields must be completed before publishing a visible link. |
| Recipe references | Up to 24 manual choices per grid or list, one for a featured block, 200 references per document. Latest shows 12 of the owner’s public recipes. Up to six cookbook sources use their first 24 available entries. |
| Cookbook references | Up to 250 manual IDs per shelf, 500 per document. Automatic shelves show the first 12 public books, featured first, then recently changed. Columns range from one through four and collapse on small screens. |
| Photos | Same [decoder](../../RecipeHub.Api/Services/CollectionCover.cs) as COLLECTIONS1. JPEG or PNG up to 3 MiB, 6,000 per axis, 12 million pixels. Single-frame normalization, orientation, longest side up to 1,600 and metadata-free JPEG output. One decoder at a time. 128 photos and 64 MiB per owner. The next successful upload removes unreferenced images older than 24 hours, retaining references in all three stored documents. |

## Resolution and display

The [collection reader](../../RecipeHub.Api/Services/CollectionReader.cs) supplies current recipe rows, creator handles and stored translations. References are selections, never stored copies of other creators’ titles, images, nutrition or recipes. Manual selections preserve order. A selected cookbook must be public and belong to the profile owner. Shelf counts and fallback photographs derive from currently available recipe joins. A removed reference can reappear when public again. Public responses omit the raw selection arrays, hidden blocks and unavailable cards. A projection includes `owner`, a filtered `document` and `recipes` and `books` dictionaries keyed by block ID. The resolver does not query settings, pantry, groceries, meal plans, targets, budgets or assistant grants.

Both profile routes first request this projection. A 204 continues into the existing legacy code. Errors fail closed. The editor and public page use a shared Angular component with container queries. In edit mode, plain-text editable elements emit changes and receive updated text through the DOM text property. The text block parses only bold and italic runs into interpolated Angular text. All theme values flow through fixed bindings. The public page uses the existing recipe slug and collection routes, per-card creator labels and live photos. Dynamic sections with no available content are omitted.

The [editor](../../RecipeHub/src/app/studio/studio.component.ts) keeps up to 50 undo steps, clears redo after divergent edits and requires confirmation for a template, publication or restore. Autosave waits 1.1 seconds after a change. If edits arrive during a write, its completion queues the new document with the returned version. Failed writes leave the editable document in memory. A 409 stops further writes until reload. The editor offers JSON export and warns on departure with pending changes. Logout and account changes dispose subscriptions and private image URLs.
