# PROFILE2 · Multi-page recipe websites

[Open the offline gallery](review/profile2/index.html) · [Architecture and rendering](review/profile2/architecture.md) · [Regression evidence](review/profile2/checks.md) · [Release and dependency review](review/profile2/release.md)

**Local owner review, 28 December 2026.** The branch `codex/recipehub-profile2` starts at accepted PROFILE1 `b82f2b6`. The current checkout, earlier milestones and AUTOMATION1-DEPLOY remain separate. No push, deployment, production migration or production data access was performed. The public health endpoint was read to identify the deployed revision.

## Review this first

1. Open [Profile Studio](review/profile2/studio-desktop.jpg) from Account → Profile. The new strip switches pages without moving the familiar section list, live canvas or properties panel. The [Danish phone layout](review/profile2/studio-mobile-da.jpg) keeps the canvas above the controls.
2. Open [Pages & navigation](review/profile2/studio-pages.jpg). A new page starts privately. Choose a title, slug and metadata, arrange pages and mark the pages for the next publication. The homepage always participates. [Navigation](review/profile2/studio-navigation.jpg) has independent labels, ordering, section links, public cookbooks, HTTPS links and dropdowns. Compare [desktop](review/profile2/dropdown-desktop-en.jpg) and [mobile](review/profile2/dropdown-mobile-da.jpg).
3. Reuse an image from the [media library](review/profile2/studio-media.jpg). Check storage and saved versions, assign alternative text and adjust each placement’s crop and focal point. The same photograph can have different crops across pages. Design applies shared type, colour, width, spacing, header, logo, buttons, social links and footer choices. Text contrast guidance appears next to colours.
4. Save privately, close and reopen. [Recovery](review/profile2/studio-recovery.jpg) offers unsaved local edits to the same account. [Publication history](review/profile2/studio-history.jpg) keeps ten distinct editions. Preview and restore any edition into a private draft. Publish explicitly to replace the live site.
5. [Recipe visibility](review/profile2/recipe-visibility.jpg) is available from the account profile and at `/visibility`. Creators can withdraw a recipe, read its private copy and restore publication. Existing plan and collection records survive. Public cards, photos, search results and direct recipe links stop working while the recipe is private.

## Four example websites

Each isolated cook has three published pages and a fourth page left in draft. These are captures of locally published sites. The disposable accounts are excluded from release data.

| Cook | Homepage | Inside page | Phone |
| --- | --- | --- | --- |
| Anna · Editorial | [The Sunday Table](review/profile2/editorial-desktop-en.jpg) | [Recipe search, categories and cookbook carousel](review/profile2/editorial-inside-desktop-en.jpg) | [Recipes](review/profile2/editorial-inside-mobile-da.jpg) |
| Liva · Nordic | [Salt & Stilk](review/profile2/nordic-desktop-en.jpg) | [Market diary and masonry gallery](review/profile2/nordic-inside-desktop-en.jpg) | [Field notes](review/profile2/nordic-inside-mobile-da.jpg) |
| Theo · Midnight | [After Hours](review/profile2/midnight-desktop-en.jpg) | [Supper club, carousel and two-column story](review/profile2/midnight-inside-desktop-en.jpg) | [Supper club](review/profile2/midnight-inside-mobile-da.jpg) |
| Inés · Mediterranean | [Casa Inés](review/profile2/mediterranean-desktop-en.jpg) | [Family story with an arched photograph and quotation](review/profile2/mediterranean-inside-desktop-en.jpg) | [About](review/profile2/mediterranean-inside-mobile-da.jpg) |

## Release decision

The [public health check](https://recipes.api.sezginsahin.dk/api/health/ping) returned `2970c05cc74ddb866c5a232d5b3e9d22cd98d5dc`. That commit is an ancestor of this worktree. AUTOMATION1 `e6ae90f` is present locally through merge `570abeb`. The checked endpoint did not establish that AUTOMATION1 is live. Check again immediately before release, compare the actual schema history and reconcile any newer changes.

[Combined proposal](review/profile2/combined.sql) · [PROFILE2-only proposal](review/profile2/profile2.sql) · [Approval gates and rollback](review/profile2/release.md)

**Keep this build local.** The inherited ImageSharp package has outstanding advisories. Confirm licence eligibility, qualify a patched decoder and rerun the integration checks before release. The metadata and sitemap endpoints still need deployment routing. Production crawler behaviour, real devices, assistive technologies and load have not been verified.

## COMMUNITY1 recommendations

- Begin with opt-in creator discovery and follows. Derive public cards from current visibility at read time. Use stable IDs in saved follows, then resolve current handles and page paths.
- Keep publication and indexing separate from social consent. Give creators explicit directory participation, blocking and reporting controls before enabling unsolicited interactions.
- Preserve author credit and links for every save. Apply withdrawal, account closure and blocking across feeds, notifications, bookmarks, previews and image access. Test revocation with warm caches and multiple workers.
- Add moderation queues with rate limits, appeals and an audit log before opening comments. Keep private plans, pantry data, shopping history, automation grants and recovery data out of community ranking and analytics.
