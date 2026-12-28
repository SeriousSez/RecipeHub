# Collections API and rendering contract

[Owner review](../../RECIPEHUB-COLLECTIONS1.md) · [Controller](../../RecipeHub.Api/Controllers/CollectionsController.cs) · [Reader](../../RecipeHub.Api/Services/CollectionReader.cs) · [Angular client](../../RecipeHub/src/app/collections/collection.service.ts)

## Routes

The paths below are relative to the configured API origin. Collection responses use `no-store`. Owner routes require RecipeHub’s existing bearer session. The actor comes from the validated account subject. Requests cannot provide an owner, author or arbitrary redirect.

| Method and path | Result |
| --- | --- |
| GET `/collections` | Owner summaries ordered by last change, including private and unlisted books. No cover bytes. |
| GET `/collections/{id}` | Owner detail with ordered visible cards and optional normalized JPEG as base64. |
| GET `/collections/{id}/recipe-ids` | Ordered, currently published recipe IDs for the authenticated owner’s planner. |
| GET `/collections/recipes?scope=others&search=kai&offset=0` | 24 cards per page. Scope is `all`, `mine` or `others`. Search input is limited to 100 characters. |
| POST `/collections` | Create from an edit document. Returns ID and version. |
| PUT `/collections/{id}` | Replace metadata and ordered membership with the current version. Returns ID and new version. |
| PUT `/collections/{id}/recipes/{recipeId}` | Append one recipe idempotently. Returns 204. |
| PUT `/collections/featured` | Replace the ordered list of public book IDs owned by the caller. An empty array clears it. Returns 204. |
| DELETE `/collections/{id}?version={version}` | Delete only this book and its edges. Returns 204. |
| GET `/account/public-profile` | Authenticated read of the owner’s existing profile, including when hidden. The profile update DTO is unchanged. |
| GET `/collections/public/{username}` | Anonymous public directory with featured books first. Hidden profiles and unknown owners return 404. |
| GET `/collections/public/{username}/{slug}` | Anonymous versioned page for a public or unlisted book. |
| GET `/collections/public/{username}/{slug}/cover` | Anonymous access check on each request. Returns JPEG with nosniff, or 404. |

Pass `language=Danish` or `language=English` to card search and page reads. Stored translations can supply titles. Live projected source rows supply the recipe ID, creator and photo presence. The Angular app builds photo links against the configured API origin. Public projections omit owner IDs, email, local settings, pantry, grocery data, private meals and recipe bodies. The anonymous profile endpoint retains its existing response shape.

## Example request and response

A new collection can start empty. On update include the version returned by the last successful operation. Omitted cover data keeps the existing image. Use `removeCover: true` to clear it. A duplicate uses POST with a new slug, the visible recipe IDs in order, and optionally the original cover. It opens private and carries no featured position.

```json
{
  "title": "At my table",
  "description": "Recipes to pass around.",
  "introduction": "Serve these dishes in the middle of the table.",
  "slug": "at-my-table",
  "visibility": "private",
  "recipeIds": []
}
```

A public response has the following shape. Optional null values are omitted.

```json
{
  "schemaVersion": 1,
  "collection": {
    "id": "30c863ed-b26c-43e6-9d43-395493c042f5",
    "owner": "anna",
    "title": "At my table",
    "slug": "at-my-table",
    "description": "Recipes to pass around.",
    "visibility": "public",
    "createdUtc": "2026-12-28T15:00:00",
    "modifiedUtc": "2026-12-28T15:01:00",
    "version": "f40dae1d-042a-4f3d-acf1-e3bcbce75f02",
    "recipeCount": 1,
    "hasCover": true,
    "featuredPosition": 0
  },
  "introduction": "Serve these dishes in the middle of the table.",
  "blocks": [
    {
      "type": "recipeGrid",
      "version": 1,
      "recipes": [
        {
          "id": "ebbe654a-2775-495f-b10c-f1aabccf538c",
          "creator": "kai",
          "title": "Roast squash soup",
          "hasPhoto": false
        }
      ]
    }
  ]
}
```

## Validation and consistency

- The API accepts a trimmed title of 1–100 characters, description up to 400, introduction up to 3,000 and lowercase slug up to 80 using ASCII letters, numbers and single interior hyphens. The client suggests a slug including Danish transliteration. The owner and slug form a unique key. Angle brackets and non-text controls are rejected. Text uses Angular interpolation. The renderer accepts only known schema and block versions.
- The JSON request cap is 4,300,000 bytes. `cover` is raw base64. [Cover processing](../../RecipeHub.Api/Services/CollectionCover.cs) limits decoded input to 3 MiB and checks JPEG or PNG content, dimensions up to 6,000 per axis and 12 million pixels. One decoder at a time loads a single frame, applies orientation and resizes to at most 1,600 pixels. Output is a re-encoded JPEG without source metadata. A simultaneous decode can return the image error. The user can retry.
- `Collections:PerOwner` defaults to 250 and `Collections:RecipesPerCollection` to 500. Both accept 1–2,000. `Collections:CoverStorageMiB` defaults to 64 and accepts 1–1,024. The owner lock serializes quota checks, membership changes and feature ordering in MySQL. A stale version on bulk edit or delete returns 409. Append is additive, while the latest valid featured selection replaces the previous order.
- Error responses include 400 for invalid metadata, unavailable memberships, invalid images, bad feature IDs or exceeded quotas, 401 for a missing session, 404 for foreign or unavailable books, 409 for slug collisions or stale edits and 413 for an excessive request. Business error codes are localized by the client.
- The [EF query filters](../../RecipeHub.Infrastructure/RecipeHubContext.cs) hide withdrawal markers’ recipes and required dependent reads without deleting underlying rows. The writer explicitly loads hidden joins only for owner-side replacement and quota accounting. The reader joins ordered entries with current attributed catalogue rows. Recipe cache hits also recheck withdrawal. Existing image caching outside collections can retain previously downloaded photographs. Monitor page-cache hit rates when withdrawal markers are in use.

## PROFILE1 and PROFILE2

Use separate draft and published revisions keyed by a stable profile ID and page ID. Validate a typed block list with stable block IDs, schema versions and bounded content. Start with a hero, plain text, featured recipes and a collection showcase. Store references and presentation choices, then resolve public data again on each read. Publication must never freeze a revoked recipe, an unlisted collection or an owner-only cover into a public snapshot. Use a preview-only authenticated endpoint and explicit publish with optimistic version checks.

For PROFILE2 add galleries, carousels, navigation and multiple pages. Permit vetted typography and palette tokens, bounded spacing, controlled responsive presets and validated internal routes. Keep hide/show settings above the renderer. Avoid user HTML, stylesheets, scripts and arbitrary embeds. Consider handle and slug aliases with revocation checks before offering permanent links.

Future weekly planning can compose the ordered recipe query with creator, nutrition and budget constraints inside the authorized planning service. Recheck publication and ownership before proposing or confirming a plan. Reuse the existing serving, nutrient and grocery calculation paths. Keep plan documents, pricing and private shopping state outside public DTOs.
