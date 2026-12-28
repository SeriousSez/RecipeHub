# COLLECTIONS1 · Personal cookbooks

**Ready for local owner review.** [Open the screenshot gallery](review/collections/index.html) · [Review the proposed SQL](review/collections/migration.sql) · [Read the API contract](review/collections/architecture.md) · [See the test results](review/collections/checks.md)

## What changed

Signed-in cooks can open **My collections** from their account menu at `/collections`. A new cookbook starts private. Give it a title, link name, description, introduction and cover, then search the catalogue by source title or creator. Filter by ownership, select several recipes and order them by dragging or using the labelled arrows. A duplicate starts as a private draft with the same visible recipes, order and cover. Deleting a book leaves its recipes intact.

The bookmark button on recipe details, catalogue cards and rows, personal recipe rows and cookbook cards opens **Save to collection**. It can add a recipe to multiple books or start a new one. Entries point to source recipe IDs. The source creator, yield, nutrition and ingredients remain with the recipe.

**Account → Profile** has a separate featured collection selector with ordering controls. It preserves the existing theme, biography, recipe highlights and profile visibility. Owners can now reopen a hidden profile. The public profile includes a link to the public shelf. The existing `/profile/:username` route remains available alongside `/@username`.

**Food plan → Choose a recipe** offers the owner’s collections. Selecting one narrows the existing selector and keeps its recipe objects, serving calculations and grocery flow. No automatic planner, new shopping writes or profile builder were introduced.

## Review examples

These are synthetic cooks in a disposable database. The example routes only work while the [local fixture](review/collections/checks.md) is running. The linked captures are available offline.

| Page | Desktop | Mobile |
| --- | --- | --- |
| `/@anna/collections/at-my-table` · six dishes by Anna and Kai | [Grid](review/collections/cookbook-desktop-en.jpg) | [Grid](review/collections/cookbook-mobile-da.jpg) · [List](review/collections/list-mobile-da.jpg) |
| `/@anna/collections/slow-sundays` · two recipes by Kai | [Slow Sundays](review/collections/slow-sundays-desktop-en.jpg) | [Anna’s featured books](review/collections/profile-mobile-da.jpg) |
| `/@anna/collections/garden-bowl` · public, absent from highlights | [The garden bowl](review/collections/garden-bowl-desktop-en.jpg) · [Shelf](review/collections/shelf-desktop-en.jpg) | |
| `/@anna` and `/profile/anna` | [Citrus profile](review/collections/profile-desktop-en.jpg) | [Danish profile](review/collections/profile-mobile-da.jpg) |
| Owner tools | [Library](review/collections/workspace-desktop-en.jpg) · [Profile editor](review/collections/profile-editor-desktop-en.jpg) · [Meal picker](review/collections/meal-picker-desktop-en.jpg) | [Editor](review/collections/editor-mobile-da.jpg) |

## Decisions for owner review

- A public profile lists public books. Hiding the profile hides its shelf and biography. Public and unlisted book links remain independently accessible, with the owner’s handle. **Anyone with an unlisted link can open it.** Unlisted is a discovery setting. Private books require the owner’s authenticated workspace. Making a featured book non-public clears its position.
- The production catalogue had no recipe privacy field. The new `PrivateRecipes` table supports withdrawal without rewriting the existing catalogue. A marked recipe is excluded from all book views, selection, profile highlights and normal recipe queries. This milestone does not add a recipe publication editor. The isolated checks exercise the marker directly. Weekly private meals remain a separate entity and cannot be selected as catalogue recipes.
- A hidden recipe stays linked until deleted or an editor replaces the book’s ordered membership without it. Re-publishing restores retained links. An owner saving an editor opened before withdrawal gets an unavailable-recipe error and must reload. Previously downloaded files and browser caches cannot be recalled.
- Limits default to 250 books, 500 recipes per book and 64 MiB of normalized covers per owner. Public covers fall back to the first available recipe photo. An empty book without a photograph uses a text-only opening. The private library omits cover thumbnails until editing. Changes to handles or slugs change existing links. There is no alias history.
- English and Danish labels are provided. Other interface languages use the app’s English fallback for new strings. Recipe cards use existing stored translations when current. Search matches source titles and creator handles. Cookbook prose belongs to the curator and stays in the language supplied.

## Database proposal and release boundary

The branch `codex/recipehub-collections1` starts at [the verified production revision](https://github.com/SeriousSez/RecipeHub/commit/2970c05cc74ddb866c5a232d5b3e9d22cd98d5dc). Public health and GitHub master agreed during preparation. No push, workflow dispatch, deployment or production database access was performed.

[Migration 20261228193000](RecipeHub.Infrastructure/Migrations/20261228193000_AddRecipeCollections.cs) creates three InnoDB tables. `RecipeCollections` owns the metadata, cover and optimistic version. `CollectionRecipes` has a composite primary key and a position index. `PrivateRecipes` has one row per withdrawn recipe. MySQL foreign key types follow the current user and recipe key collations. Owner deletion cascades to collections. Recipe deletion removes links and its privacy marker. No legacy table changes, data copies or backfills are needed. The EF snapshot is updated. The [SQL proposal](review/collections/migration.sql) is the collections transaction extracted from the tested EF upgrade batch on the verified base.

1. Before release, recheck GitHub master, public health, the migration history and concurrent release work. The separate AUTOMATION1 candidate `e6ae90f` introduces `20261228000400_AddAssistant` and a .NET 10 path. If it ships, reconcile on its verified revision. Merge both EF configurations and snapshots, startup registrations, API dependencies, routes, translations, test harness options and history expectations. Regenerate the migration delta and repeat the combined migration, authentication, browser and target-runtime checks. Keep automation permissions unchanged unless separately approved.
2. With approval, verify a restorable backup, schema prerequisites, absence of the three target tables, maintenance access and available storage. Rehearse on an isolated copy. Review ImageSharp 3.1.12 dependency licensing and current advisories for the deployment. Validate proxy request limits and memory with real covers. The SQL uses session variables and prepared statements. MySQL DDL can commit before a later step fails. Inspect any partial state and history before proceeding.
3. Production startup still refuses pending migrations. Obtain explicit owner authorization before each production action. Coordinate the reviewed database change, API and web release. Verify no pending migrations, counts and foreign keys, existing links and private access denial. Compare baseline recipes, profile highlights, serving totals and shopping state.
4. For rollback, retain the additive tables and data. A pre-COLLECTIONS1 API cannot enforce privacy markers. Keep public reads closed if any markers exist until a compatible API is restored. The guarded downgrade refuses populated collection, privacy, shopping, weekly or provider tables. Never clear user data to satisfy it. Use a reviewed recovery plan for partial DDL or a populated installation.

## Next milestone

For PROFILE1, start with a versioned page document, immutable published revisions and an authenticated draft preview. Reuse the collection shelf and recipe grid. Keep the profile editor operable while new content is authored, and explicitly publish a validated snapshot. See the [rendering contract and recommendations](review/collections/architecture.md) for scope and privacy checks.
