# PROFILE1 validation

[Owner notes](../../RECIPEHUB-PROFILE1.md) · [Screenshot gallery](index.html) · [Selected test output](results.txt)

## Results on 28 December 2026

| Local check | Result |
| --- | --- |
| Angular production | Passed. 1.40 MB initial assets, 44.77 kB lazy Studio chunk. |
| Windows API package | Passed. Self-contained .NET 10 win-x86 build contains the embedded planner and ImageSharp. |
| Angular / Jasmine | 119 passed in Chrome Headless, including template variants, stable undo, divergent redo, localization, collections, planner and assistant. |
| .NET translation, security and reliability | 85 passed on .NET 10. The explicit anonymous route list includes only three new site GETs. |
| .NET AI | 27 passed on .NET 10. |
| MySQL shopping and AUTOMATION1 | 85 passed, including upgrade SQL, EF snapshot parity, guarded downgrade, backup equality, cross-account isolation, assistant authorization, receipt recovery and revocation. |
| MySQL COLLECTIONS1 and Studio | 50 passed, including 20 new Studio checks. Fresh database, legacy import, simultaneous initial saves, stale versions, image normalization, foreign image rejection, link and schema validation, publication IDs, dynamic content, hidden sections, visibility changes, restore, backup and restore equality. |
| COLLECTIONS1 browser walkthrough | Passed against the .NET 8 fixture. Desktop and touch layouts, direct links, attribution, book CRUD, selection, ordering, profile settings, copy and meal picker. The two missing book 404s were expected. |
| PROFILE1 browser walkthrough | Passed against the .NET 10 fixture. Four designs, both profile routes, 28 screenshots, no uncaught application errors or detected document overflow. The single draft 503 was injected by Playwright to test retry. |

The five counted suites total **366 passing checks**. Builds and browser walkthroughs are separate. The automation and collections database runs each include their own environment and backup checks. Negative cases intentionally provoke HTTP errors, SQL collisions and guarded rollback failures. The harness asserts the expected response.

## Browser evidence

[Playwright exercise](../../tests/RecipeHub.GroceryChecks/studio.cjs) uses fresh Chrome contexts. Anna cancels then accepts a template, changes type and accent, uploads a cover, edits the heading directly, undoes and redoes it, and adds a call to action. She creates a recipe showcase, filters for another creator, picks three recipes, drags the section, uses keyboard moves and edits the cookbook selection. The walkthrough also adds an image with alternative text and a caption, a divider and formatted text, then duplicates, hides and removes sections. The desktop editor switches to a phone preview. Danish phone captures show the section list and properties.

The test saves privately, interrupts an autosave, retries, compares the full legacy page text before and after the draft and publishes through the UI. Anonymous visitors verify the title, metadata, sharing fallback and original links. The isolated fixture then marks Kai’s soup private. The test waits for that database commit, checks the API response, reloads the anonymous page and verifies that the recipe is gone. It publishes a second heading, restores the first version privately, verifies visitors still see the second, then republishes and checks the first heading without the withdrawn recipe. Other synthetic cooks exercise the remaining templates. The screenshot gallery records the three-card version before withdrawal. The final restored version has two Kai recipes.

The separate [collection walkthrough](../../tests/RecipeHub.GroceryChecks/collections.cjs) used a fresh database and wrote its regression screenshots under ignored build output. The accepted COLLECTIONS1 captures are unchanged. Both walkthroughs reroute only the API base in the locally served Angular bundle and block external browser traffic except the existing Font Awesome kit when requested. Clipboard writes use a test substitute. Test servers bind only to loopback. The fixture clears application configuration, generates a signing key and uses temporary Docker credentials.

## Reproduction

Use the isolated worktree, Node with Playwright resolvable, Chrome, .NET 8 and 10 tooling, Docker with the local `mysql:8.4` image and free loopback ports. Reuse the JPEGs described below. Keep live provider variables unset. Run the scripts from the root, one database fixture at a time.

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

The automation harness builds the planner first. The SQL proposals in this directory are the final three and final one transactions respectively from its exported `artifacts/upgrade.sql`. Package and test runs used `NuGetAudit=false` for local restores. No current dependency audit is implied.

For Studio UI checks, start `./tests/RecipeHub.GroceryChecks/run.ps1 -Studio -Serve -Net10`. When the collection fixture prints its readiness line, run the following in a second terminal. The test creates real publications inside this disposable instance, so start a fresh fixture for a repeat.

```powershell
node tests/RecipeHub.GroceryChecks/studio.cjs --icons
New-Item -ItemType File -Force tests/RecipeHub.GroceryChecks/bin/Release/net10.0/stop.fixture
```

For the legacy walkthrough, start `./tests/RecipeHub.GroceryChecks/run.ps1 -Collections -Serve` and wait for readiness, then run the following in a second terminal.

```powershell
$env:COLLECTION_SHOTS = '.build/regression/'
node tests/RecipeHub.GroceryChecks/collections.cjs --icons
New-Item -ItemType File -Force tests/RecipeHub.GroceryChecks/bin/Release/net8.0/stop.fixture
```

## Photography and scope

The real Unsplash food photographs were reused from the accepted [COLLECTIONS1 source list and crop instructions](../collections/checks.md#photography) under the [Unsplash license](https://unsplash.com/license). Anna’s banner uses the [table spread](https://images.unsplash.com/photo-1490645935967-10de6ba17061), Liva’s the [salad](https://images.unsplash.com/photo-1540189549336-e6e99c3679fe), Theo’s the [pizza](https://images.unsplash.com/photo-1513104890138-7c749659a591) and Inés’s the [pasta](https://images.unsplash.com/photo-1473093295043-cdd812d0e601). The review worktree has local source JPEGs under ignored `.build/photos`. The UI exercise needs those files. No generated imagery, external catalogue queries or production seeding were used.

The gallery is offline and the disposable databases were stopped after validation. Mobile captures use Chrome touch emulation, including a 390 × 844 viewport. These tests do not establish device, native sharing, assistive technology, hosting or production load compatibility.
