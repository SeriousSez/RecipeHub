# Validation · 28 December 2026

[Owner review](../../RECIPEHUB-PROFILE2.md) · [Selected test output](results.txt) · [Offline gallery](index.html)

## Automated results

| Suite | Passed | Coverage |
| --- | ---: | --- |
| Angular Jasmine, Chrome Headless | 122 | Existing UI and planner, templates, translations, independent page copies, slug rules, image references, contrast, persisted edits and account separation |
| .NET translation, security and reliability | 85 | Route permissions, security boundaries, cache and image handling |
| .NET AI | 27 | Existing AI service regressions |
| MySQL shopping and AUTOMATION1 | 85 | EF parity, migration order, SQL rehearsal, downgrade guards, restoration, two-process consistency, consent, revocation and planner |
| MySQL COLLECTIONS1 and Studio | 67 | 37 Studio checks, existing cookbook suite, database isolation and logical backup restore |
| **Total** | **386** | Browser walkthroughs, builds and gallery checks counted separately |

The Angular production build succeeded with 1.42 MB initial assets and an 87.88 kB lazy Studio chunk. The self-contained .NET 10 win-x86 build includes the bundled planner and ImageSharp. The isolated .NET 8 fixture also built and served the original collections walkthrough. The MySQL 8.4.13 fixtures used random credentials, loopback-only ports, cleared application configuration, disposable signing keys and synthetic accounts. The regular upgrade fixture exercised all seven releases after its baseline, including the production history-only migration. Both database suites restored a logical backup to a second isolated database and compared ordered data.

The combined downgrade regression initially found that MySQL could remove the new columns before an older guard refused the remaining downgrade. The new guard now inspects the earlier protected tables before its first ALTER. The rerun verified the history stayed intact. The website walkthrough also exposed a missing carousel allowlist entry. Both carousel layouts now run in the API regression fixture.

## Browser evidence

- [COLLECTIONS1](../../tests/RecipeHub.GroceryChecks/collections.cjs) completed desktop and mobile public browsing, original route checks, book management, ordering, profile editing and meal selection. The two missing-book HTTP 404 responses are deliberate.
- [PROFILE1](../../tests/RecipeHub.GroceryChecks/studio.cjs) ran all four template journeys on a fresh .NET 10 database, including private saving, an injected HTTP 503 for retry, publication, withdrawn cards, previous-edition restore and explicit republication. Original milestone captures remain untouched.
- [PROFILE2](../../tests/RecipeHub.GroceryChecks/websites.cjs) then published three real fixture pages and one excluded page for each cook using the authenticated API. Chrome tested English desktop and Danish phone rendering, filtered navigation, keyboard dropdowns, metadata, canonical redirects, cross-page sections, category and text filtering, reduced-motion carousel controls, Studio page creation, duplicate, delete, ordering, reservation errors, photo search and reuse, focal crop, conflict handling and revision previews. A second writer deliberately triggered HTTP 409. The test exercised recipe withdrawal, authenticated private reading and republication. Browser traffic to the embedded player was blocked. The test checks the absence of an iframe before consent and its generated privacy-enhanced source after consent.
- Recovery was tested by closing the page before autosave, carrying only persisted recovery entries to fresh browser contexts and logging in independently as another cook and the original cook. The other cook saw no recovery prompt or private edit. The original cook recovered and privately saved it.
- The [gallery](index.html) contains 27 distinct, unedited Chrome captures from the application. Each image decoded in the offline HTML at both 1440 × 960 and 390 × 844. Full inside-page captures include the entire scroll height. Phone evidence uses Chrome touch emulation. The tests report no uncaught application errors or horizontal document overflow in the captured views.

## Reproduction

Use an isolated checkout with Node, npm, .NET 8 and 10 tooling, Chrome, Playwright resolvable by Node, Docker with a local `mysql:8.4` image and free ports 4200 and 55893. Keep live provider variables unset. Ensure the source JPEGs described below are present under ignored `.build/photos`. Run the following from the worktree root. Run database fixtures one at a time.

```powershell
npm.cmd --prefix RecipeHub ci --legacy-peer-deps
npm.cmd --prefix RecipeHub run build-prod
npm.cmd --prefix RecipeHub test -- --watch=false --browsers=ChromeHeadless
dotnet test tests/RecipeHub.TranslationTests -c Release -p:PilotNet10=true
dotnet test tests/RecipeHub.AiTests -c Release -p:PilotNet10=true
./tests/RecipeHub.GroceryChecks/run.ps1 -Net10 -Automation
./tests/RecipeHub.GroceryChecks/run.ps1 -Net10 -Studio
dotnet publish RecipeHub.Api -c Release -r win-x86 --self-contained true -p:PilotNet10=true -p:IncludeAssistantPlanner=true -o .build/worker
```

For the profile walkthrough, start `./tests/RecipeHub.GroceryChecks/run.ps1 -Net10 -Studio -Serve` and wait for the collection readiness line. In a second terminal run the following in order. The second walkthrough uses the publications made by the first.

```powershell
$env:STUDIO_SHOTS = '.build/profile-regression/'
node tests/RecipeHub.GroceryChecks/studio.cjs --icons
node tests/RecipeHub.GroceryChecks/websites.cjs --icons
New-Item -ItemType File -Force tests/RecipeHub.GroceryChecks/bin/Release/net10.0/stop.fixture
```

For the legacy walkthrough, start a new `./tests/RecipeHub.GroceryChecks/run.ps1 -Collections -Serve` and wait for readiness. In the second terminal run the following.

```powershell
$env:COLLECTION_SHOTS = '.build/books-regression/'
node tests/RecipeHub.GroceryChecks/collections.cjs --icons
New-Item -ItemType File -Force tests/RecipeHub.GroceryChecks/bin/Release/net8.0/stop.fixture
```

The Chrome harness rewrites only the API base in the locally served Angular bundle, permits the existing icon kit when requested and blocks other external browser requests. Session initialization is restricted to the top-level local site. No live login or real account data is needed.

## Photography

The examples reuse the genuine food photography from the accepted [COLLECTIONS1 source list and crop instructions](../collections/checks.md#photography) under the [Unsplash licence](https://unsplash.com/license). Review sources include the [table spread](https://images.unsplash.com/photo-1490645935967-10de6ba17061), [garden salad](https://images.unsplash.com/photo-1540189549336-e6e99c3679fe), [farfalle](https://images.unsplash.com/photo-1473093295043-cdd812d0e601), [eggs on toast](https://images.unsplash.com/photo-1482049016688-2d3e1b311543), [sourdough](https://images.unsplash.com/photo-1476224203421-9ac39bcb3327), [pizza](https://images.unsplash.com/photo-1513104890138-7c749659a591) and [soup](https://images.unsplash.com/photo-1476718406336-bb5a9690ee2a). No generated imagery was used. The raw fixture photos are excluded from Git and deployment.

## Limits

Local restore and package commands used `NuGetAudit=false`. See the separate [dependency assessment](release.md). The new Favorites test exercises an existing EF multiple-collection include warning. Review its query plan at scale following cache removal. The tests did not qualify real screen readers, physical devices, hosted IIS routing, live video playback, crawler indexing, social network previews, sustained traffic or peak process memory. The fixture verifies navigation controls by keyboard and recovery across clean contexts. It cannot guarantee that browser storage survives a device cleanup or a user clearing site data.
