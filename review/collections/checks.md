# COLLECTIONS1 validation

[Owner review](../../RECIPEHUB-COLLECTIONS1.md) · [Screenshots](index.html) · [Selected test output](results.txt)

## Local results

| Check | Result |
| --- | --- |
| Angular production build | Passed with a 1.36 MB initial bundle. Cookbook and workspace are lazy chunks. |
| Windows API packaging | Self-contained .NET 8 win-x86 publish succeeded locally with the ImageSharp assembly. |
| Angular and Jasmine | 108 passed in Chrome Headless, including planner object identity, selection, ordering and language key parity. |
| .NET translation, security and reliability suite | 85 passed. Exactly three new anonymous GET routes are allowed. Other controller routes challenge unauthenticated callers. |
| .NET AI suite | 27 passed. |
| MySQL shopping regression harness | 50 checks passed, including upgrade batch, partial DDL, populated downgrade guard, EF snapshot parity, concurrency, receipt recovery, account boundaries and backup/restore. |
| MySQL collection harness | 30 checks passed, including two synthetic accounts, withdrawal after cache warmup, creator deletion through the recipe API, quota enforcement, invalid image rejection, valid PNG and JPEG, duplicate slugs, unlisted links, profile order and meal servings. |
| Separate MySQL schema scenarios | Both fresh installation and legacy upgrade passed with 39 project migrations and mapped columns checked. The shopping upgrade also retains a simulated history-only migration. |
| Browser walkthrough | Passed on the production Angular build rerouted to the local API. English desktop 1440 × 960 and Danish touch emulation 390 × 844. |

The five counted suites total **300 passing checks**. MySQL ran on disposable loopback-only 8.4.13 containers with randomly generated credentials. The fixture clears application configuration, uses synthetic accounts and a temporary signer, and loads no live recipe, profile or grocery data. Negative tests deliberately exercise failures. The two missing-book browser requests returned the expected 404s.

[Playwright](../../tests/RecipeHub.GroceryChecks/collections.cjs) verified public grid and list layouts, both profile routes, original authors, empty and missing books, selecting multiple recipes, text search, ownership filtering, drag and keyboard moves, cover upload and removal, private duplication, deletion, saving from a card, opening the detail dialog, profile reordering and adding a two-serving meal. The clipboard fallback ran against a test substitute to preserve the system clipboard. Chrome captured actual app pages. Full-length images extend the viewport vertically so fixed navigation remains at the bottom. Separate viewport images preserve original dimensions.

No live migrations, hosted IIS tests, physical phone checks, screen reader audit, native OS share-sheet test, production traffic or load test were performed. The browser test waits for rendered content and checks horizontal overflow. The local packaging run does not establish hosting compatibility or approve a release.

## Reproduction

Run from the isolated worktree root. The test tools expect the repository’s .NET 8 dependencies, Node, Chrome, Playwright resolvable from Node, Docker with the local `mysql:8.4` image and free loopback ports. Build artifacts, dependency folders, downloaded photos and raw logs are excluded from Git.

```powershell
dotnet test tests/RecipeHub.TranslationTests -c Release
dotnet test tests/RecipeHub.AiTests -c Release
npm.cmd --prefix RecipeHub ci --legacy-peer-deps
npm.cmd --prefix RecipeHub run build-prod
npm.cmd --prefix RecipeHub test -- --watch=false --browsers=ChromeHeadless
./tests/RecipeHub.GroceryChecks/run.ps1
./tests/RecipeHub.GroceryChecks/run.ps1 -Collections
```

For the browser fixture, start `./tests/RecipeHub.GroceryChecks/run.ps1 -Collections -Serve` and wait for the collection browser readiness line. In a second terminal run `node tests/RecipeHub.GroceryChecks/collections.cjs`. The test serves Angular on loopback port 4200, rewrites only the API base in the served JS to port 55893 and uses fresh Chrome contexts. Passing `--icons` permits the app’s existing Font Awesome kit and font assets, as in the final captures. The remaining external requests are blocked during the walkthrough.

For a manual preview with the fixture running, use `node tests/RecipeHub.GroceryChecks/collections.cjs --preview` and open `http://localhost:4200/@anna` in a fresh disposable browser profile. Use only the synthetic account created in [CollectionChecks.cs](../../tests/RecipeHub.GroceryChecks/CollectionChecks.cs). Do not use a normal signed-in browser or production credentials. End the preview with Ctrl+C. Signal the fixture to tear down its disposable database using the following command.

```powershell
New-Item -ItemType File -Force tests/RecipeHub.GroceryChecks/bin/Release/net8.0/stop.fixture
```

## Photography

The examples use genuine food photographs from Unsplash under its [photo license](https://unsplash.com/license). Source images are used only by the local fixture. No catalogue assets or synthetic account data are seeded into production. A fresh checkout without these local files uses the repository’s existing food photograph in the fixture. The review captures retain the selected examples.

| Use | Original asset |
| --- | --- |
| At my table | [Breakfast spread](https://images.unsplash.com/photo-1490645935967-10de6ba17061) |
| Farfalle | [Pesto pasta](https://images.unsplash.com/photo-1473093295043-cdd812d0e601) |
| Soup | [Squash soup](https://images.unsplash.com/photo-1476718406336-bb5a9690ee2a) |
| Garden bowl | [Salad](https://images.unsplash.com/photo-1540189549336-e6e99c3679fe) |
| Slow Sundays | [Eggs on toast](https://images.unsplash.com/photo-1482049016688-2d3e1b311543) |
| Rosemary pizza | [Pizza](https://images.unsplash.com/photo-1513104890138-7c749659a591) |
| Sourdough | [Bread and greens](https://images.unsplash.com/photo-1476224203421-9ac39bcb3327) |

To reproduce the crops, save the JPEGs under `.build/photos` with their full numeric and alphanumeric source ID followed by `.jpg`. Omit the `photo-` prefix and request `?w=1200&h=900&fit=crop&q=82&fm=jpg`.
