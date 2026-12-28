# Release proposal and dependency qualification

[Owner review](../../RECIPEHUB-PROFILE2.md) · [Combined SQL](combined.sql) · [PROFILE2 SQL](profile2.sql) · [EF migration](../../RecipeHub.Infrastructure/Migrations/20261228220000_AddProfileWebsites.cs)

## Deployment baseline

On 28 December 2026 a read-only [health request](https://recipes.api.sezginsahin.dk/api/health/ping) reported `2970c05cc74ddb866c5a232d5b3e9d22cd98d5dc`. Git verified that revision as an ancestor of PROFILE2. The accepted PROFILE1 commit `b82f2b6` already contains COLLECTIONS1 `ca597b0` and the local AUTOMATION1 release candidate `e6ae90f` through merge `570abeb`. The health response gives the API revision. It cannot confirm live database history, frontend revision, secrets, feature flags or pending changes in a separate release worktree.

Treat the following as a proposal pending separate approval. No production schema inspection, migration, push or deployment was performed.

| Ordered EF migration | Change |
| --- | --- |
| `20261228000400_AddAssistant` | Existing scoped assistant accounts and operation drafts |
| `20261228193000_AddRecipeCollections` | Ordered cookbook entries and recipe withdrawal markers |
| `20261228210000_AddProfileStudio` | Owner sites and normalized JPEG storage |
| `20261228220000_AddProfileWebsites` | Nullable publication timestamps, bounded archive and alias map on ProfileSites, alt text and caption on ProfilePhotos |

The two SQL files are alternative extracts of the rehearsed EF upgrade. The combined extract begins after `20261228000300_AddWeeklyMealsAndProviderUsage`. The single-migration extract assumes PROFILE1 is already installed. Use at most one. For any other verified baseline regenerate the correct delta. Existing documents, profile settings, credentials, history-only entries and photos need no backfill. The migration keeps the original schema names and key collations.

### Approval and rollout sequence

1. Recheck API health and compare the actual deployed source, current remote head, AUTOMATION1 release work and this branch. Reconcile newer changes in another release worktree. Confirm the applied EF IDs, live column definitions, MySQL version and collations with approved read-only access. Keep the known history-only migration. Preserve bearer ownership rules, assistant scopes, revocation, provider budgets, CORS, startup migration refusal and the manual release gate.
2. Resolve the decoder findings below. Build the production Angular bundle and the same .NET 10 self-contained win-x86 worker with the planner embedded. Verify IIS runtime, handler and request limits, filesystem permissions, signing configuration, mail, OAuth issuer and callback settings. Keep production secrets out of the bundle. Leave assistant enablement and schedules under existing owner control.
3. Rehearse the verified delta on an isolated restored clone. Check capacity for data, backup, temporary DDL and binary logs. Test rollback guards, actual restore, profile revocation, stale saves, existing route aliases, automation session revocation and single-worker memory under concurrent requests. Confirm the last known good packages and a time-stamped restorable database backup.
4. After explicit owner approval, drain writes, take the final backup and apply only the reviewed delta under operator control. MySQL DDL can commit before a later statement fails. Stop on any failure, inspect columns and history and reconcile before continuing. Never blindly replay a partially applied batch or mark it complete. Deploy the compatible API, then the SPA. Avoid mixed-version writers. Reopen traffic only after migrations, health, anonymous denials, withdrawal, mobile navigation, image access, permissions and assistant smoke checks pass.
5. The SPA serves the visible pages and their live metadata. For crawlers that skip JavaScript, route a trusted server-rendered head or the approved sharing endpoint through the public host. Publish the sitemap on the site origin after checking canonical host configuration, URL counts and crawler responses. Ensure private and missing pages return a true 404 at the public origin. Do not cache visibility-sensitive HTML, JSON, redirects or photos. Purge old cached recipe photos on rollout where possible.
6. Prefer a compatible forward fix. Keep the additional columns and history on rollback. The downgrade guard stops before DDL if any protected milestone tables have data. PROFILE1 cannot interpret v2 documents. Do not revert to a build that bypasses withdrawals or exposes drafts. If necessary isolate the affected reads, restore the compatible application and backup together, reconcile intervening writes and verify revocation before reopening.

## Image qualification

The project retains its direct [SixLabors.ImageSharp 3.1.12 package](https://www.nuget.org/packages/SixLabors.ImageSharp/3.1.12) for local review. There is no new runtime package. The package's embedded LICENSE is the Six Labors Split License v1.0. It distinguishes direct commercial use, nonprofit use, qualifying open or source-available software and revenue eligibility. The direct dependency cannot rely on the transitive exception. Confirm the owner’s applicable grant and required notices before distributing. [Six Labors licensing](https://sixlabors.com/pricing/) and [v3 build requirements](https://docs-v3.sixlabors.com/articles/imagesharp/index.html) describe commercial options and the key requirement from 3.2.0.

**Outstanding release gate.** NuGet lists four high and two moderate advisories on 3.1.12. The review covered the image package. A full dependency audit remains outstanding. The [current package list](https://www.nuget.org/packages/SixLabors.ImageSharp) includes a 3.2.1 servicing candidate. Qualify an up-to-date supported patched version with a valid build key or an appropriately licensed replacement before enabling production uploads. No licence key was provisioned during this review.

| Advisory | Relevance to this upload path |
| --- | --- |
| [Histogram equalization](https://github.com/advisories/GHSA-j3p4-wp97-rph4) | The normalizer never applies this operation. |
| [TIFF T6 encoder](https://github.com/advisories/GHSA-jjfr-hcj7-qf5w) and [TIFF T4 encoder](https://github.com/advisories/GHSA-j9gm-c75j-xc9q) | Re-encoding uses JPEG exclusively. |
| [TIFF tiled fax decoder](https://github.com/advisories/GHSA-v76p-62qx-wwq2) and [BigTIFF directory parsing](https://github.com/advisories/GHSA-wmxv-xphr-5c9g) | The image path checks detected format before Identify and Load and accepts only JPEG and PNG. |
| [ICC profile parsing](https://github.com/advisories/GHSA-gwg2-r3hj-4w44) | The advisory describes the lazy Entries accessor on v3. This code never reads profile entries or invokes colour conversion and strips output metadata. Keep it covered during upgrades. |

The restricted path reduces exposure. It does not establish general decoder safety. The [normalizer](../../RecipeHub.Api/Services/CollectionCover.cs) limits raw input and normalized JPEGs to 3 MiB, 6,000 pixels per axis, 12 million pixels total and one decoded frame. It auto-orients and scales to at most 1,600 pixels on the longest side, then emits quality-84 JPEG without metadata. A process-wide semaphore permits one decode at a time. Busy decoders reject excess work. The base64 upload limit is 4,300,000 HTTP bytes. A 12 MP RGB24 raster alone costs about 34.3 MiB. Add input buffers, a base64 string, metadata, transforms, output and runtime overhead when sizing the x86 worker. Peak private bytes were not profiled.

Each account is capped at 128 photos and 64 MiB of normalized bytes. The browser requests library images in batches of twelve. Budget separately for up to eleven stored website versions including the draft, archive escaping, database overhead and backups. Current MySQL mediumtext fields and packet limits must be tested with near-limit documents. The sitemap currently enumerates all published sites and materializes the XML. Add paging and sitemap partitions before large-scale discovery.
