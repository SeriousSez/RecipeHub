# PROFILE1 · Profile Studio

[Open the offline gallery](review/profile/index.html) · [Architecture and API](review/profile/architecture.md) · [Validation and reproduction](review/profile/checks.md) · [Combined SQL proposal](review/profile/combined.sql)

**Local owner review only.** Open Account → Profile → **Open Profile Studio**, or visit `/studio` with an authenticated account. The profile visibility control still governs both versions of the page. A private draft does not change what visitors see on `/@username` or `/profile/username`.

## Review the experience

1. [Choose a template](review/profile/editor-templates.jpg). Applying it requires confirmation and can be undone. Templates preserve writing, photo references, recipe selections and extra sections. The initial document uses the existing biography, theme palette, ordered highlights and featured books.
2. [Edit on desktop](review/profile/editor-desktop-en.jpg) or [a small screen](review/profile/editor-mobile-da.jpg). Click a section and type in its heading or copy. Use the properties panel for photography, links, layout and sources. Drag a section or use its move buttons. Hidden sections stay in the document. Duplicate, remove, undo and redo are available.
3. [Set the design](review/profile/editor-design.jpg) and [curate other cooks’ recipes](review/profile/editor-curation.jpg). Choose manual, latest or cookbook selections and link to original recipes. Collections can follow the public shelf or use a custom selection and order.
4. [Preview privately](review/profile/private-preview.jpg). Saving a draft and publishing are separate actions. The [legacy page](review/profile/legacy-while-draft.jpg) remained unchanged during the walkthrough. A [failed autosave](review/profile/editor-save-recovery.jpg) kept local edits for retry. A stale editor can export its JSON and reload.
5. Compare the [first edition](review/profile/editorial-desktop-en-full.jpg) and [after withdrawal](review/profile/withdrawn.jpg). Anna’s second showcase loses Kai’s soup and the cookbook counts change on the next public read. Restoring a prior publication changes only the draft. [Republishing that draft](review/profile/restored.jpg) keeps revoked recipes out.

## Four synthetic cooks

| Cook and approach | English desktop | Danish mobile |
| --- | --- | --- |
| Anna · Editorial cookbook with a split photograph, ivory paper, two recipe grids and an offset cookbook shelf | [The Sunday Table](review/profile/editorial-desktop-en-full.jpg) | [Anna](review/profile/editorial-mobile-da-full.jpg) |
| Liva · Scandinavian minimalist with a compact wordmark, white space, a wide photograph and four columns | [Salt & Stilk](review/profile/nordic-desktop-en-full.jpg) | [Liva](review/profile/nordic-mobile-da-full.jpg) |
| Theo · Midnight chef with a centered masthead, full-bleed hero and an attributed featured recipe | [After Hours](review/profile/midnight-desktop-en-full.jpg) | [Theo](review/profile/midnight-mobile-da-full.jpg) |
| Inés · Mediterranean kitchen with arched photography, warm colours, cookbooks first and a recipe list | [Casa Inés](review/profile/mediterranean-desktop-en-full.jpg) | [Inés](review/profile/mediterranean-mobile-da-full.jpg) |

The gallery includes original viewport captures and full pages. The demo accounts and local publications live only in a disposable MySQL fixture. No push, deployment, production migration or production data access was performed. The public health endpoint was read to verify the revision.

## Integration and proposed database change

The isolated branch `codex/recipehub-profile1` starts with accepted COLLECTIONS1 at `ca597b0`. Merge `570abeb` incorporates the local AUTOMATION1 release candidate `e6ae90f`. The two share ancestor `2970c05`. On 28 December 2026 both read-only [health checks](https://recipes.api.sezginsahin.dk/api/health/ping) returned `2970c05cc74ddb866c5a232d5b3e9d22cd98d5dc`. **The health check did not confirm an AUTOMATION1 deployment.** The local merge preserves its scoped access and deployment settings. No changes were made in AUTOMATION1-DEPLOY or the accepted collections worktree.

| Migration | Purpose |
| --- | --- |
| `20261228000400_AddAssistant` | Existing AUTOMATION1 accounts and operation drafts |
| `20261228193000_AddRecipeCollections` | Accepted cookbooks, ordered edges and recipe privacy markers |
| [`20261228210000_AddProfileStudio`](RecipeHub.Infrastructure/Migrations/20261228210000_AddProfileStudio.cs) | Adds owner-keyed `ProfileSites` with three bounded snapshots and `ProfilePhotos` with normalized JPEGs. Both cascade on owner deletion. No backfill or legacy profile rewrite. |

[Combined proposal](review/profile/combined.sql) starts after the weekly/provider migration. [Studio only](review/profile/profile.sql) assumes both earlier changes already exist. These files are alternate extracts of the tested EF batch. Do not apply both. The merged EF snapshot matched the design model. The isolated test ran the entire exported upgrade from an earlier baseline, an empty downgrade, re-upgrade and backup restore. The fixture also exercised fresh creation and a simulated history-only migration.

Before release, recheck public health, the upstream commit, AUTOMATION1 changes, migration history, actual collations, available storage, application runtime and proxy body limits. Reconcile any newer release and regenerate the applicable delta. Rehearse on an isolated copy with a restorable backup. MySQL DDL may commit partway through a transaction. Inspect existing tables and history after a partial failure. Production startup still refuses pending migrations. Production actions require separate owner approval.

Keep additive data during rollback. The Studio downgrade blocks populated Studio and earlier protected tables. Avoid reverting to code that ignores withdrawn recipe markers. If recovery would serve withdrawn content, keep public reads closed pending a compatible build.

## Decisions and limits

- One page per cook with the latest and immediately preceding distinct publications. The Studio import is a starting point. Later edits to legacy profile text and highlights remain separate. Only visibility is continuously shared.
- Five system font stacks, validated colours and layout presets. Body emphasis supports bold and italics. The tool does not evaluate markup, embeds, scripts or user styles. Exact type appearance depends on installed fonts. Authors choose contrast and alternative text.
- Autosave retries are available while the tab remains open. Unsaved edits are held in memory. JSON export contains references, without image bytes. There is no automatic offline merge. A browser that has already displayed content needs a fresh read to see a revocation.
- Sharing uses the browser share sheet when available, with clipboard and manual fallbacks. Page titles and Open Graph tags are client-rendered. Crawlers that skip JavaScript may miss them. Chrome emulation covered phones. Physical devices, screen readers, load, native share sheets and hosted IIS remain unverified.

## PROFILE2

Prioritize multiple independently editable pages with stable page IDs, navigation drafts and atomic publication. Add accessible contrast guidance, focal-point cropping and a media library with retention controls. Consider longer version history, visual comparisons and recovery across sessions with explicit account separation. Server-rendered metadata and sharing previews should use the same live visibility checks.
