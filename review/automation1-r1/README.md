# AUTOMATION1-R1 • review build

**Hold for PROFILE-RELEASE1 reconciliation.** This local change starts from `3cb363878beb4380a1b507e57242721cec2fe9be`. The deployment owner must confirm the final PROFILE-RELEASE1 revision against live API health, master and the served frontend before this can become a release candidate. Reconcile any changes to the menus, assistant API, client or configuration and repeat the checks on the final base. This correction requires no schema migration, workflow change, deployment lock or new secret.

## Why saving failed

In AUTOMATION1 (`e6ae90f`), `PUT /assistant/preferences` rejected a Sunday opt-in unless the account had a saved shopping location. The same HTTP 409 code, `weekly_unavailable`, also covered disabled scheduling and disabled email. The web client turned all three into one generic message. A location used only in the current browser session does not populate the server record that the Sunday worker reads.

A read-only production check found no saved shopping locations. The release configuration enabled the assistant, weekly scheduling and email. The hosted web log connector did not return the original HTTP exchange. The status and body below were captured in a local reproduction using the archived web build, matching API source and synthetic data.

Two independent Chrome sessions used one identity created before the assistant tables existed and another registered and confirmed after the upgrade. On each, the original request returned 409. Saving only a shopping location then replaying the identical request returned 200. All 21 preference values matched on readback. The original form also sent the planner example's `days: 7`, which is outside the assistant DTO and was ignored.

## What changes

- The account menu and Food Plan both lead to the assistant. The existing settings link still works. The English and Danish menus retain profile and collections and expose Profile Studio directly.
- The overview reflects persisted state. The form separately marks unsaved edits. Missing location opens a path to the existing shopping location editor without losing planning preferences. Choose a location and use **Save to account**, then **Save preferences**. The first action only saves the shopping settings. Neither action runs a price search.
- The server distinguishes validation failures, account eligibility, scheduling availability, missing location and unavailable email. It retains the existing numeric bounds, checks usable coordinates and radius, and requires the SMTP host and sender when offering notifications. A requested notification is never dropped to make a save succeed.
- The next check follows the scheduler's Europe/Copenhagen clock, five-minute sweep, stored claim, retry window and local midnight cutoff. Times indicate the next scheduled opportunity. Hosting availability and actual email delivery remain separate operational checks.
- Proposal status uses the existing private weekly record. Approval and dismissal record the outcome in the same transaction. Old completed records without a remaining draft or recorded outcome show a closed review. No historical decision is inferred. Active MCP drafts are scoped to the current authorized grant.
- No changes to the approval protocol. A valid review, synchronized list and explicit approval are still required. Replacements retain their additional confirmation. The desktop grant still has no direct save tool.

## Local validation

The exact case is 1 adult, 460 DKK per week, 1,400–1,800 kcal and 120–140 g protein daily, 30 minutes per dish, 4 distinct mains, 3 cooking sessions, at most 2 stops, excluding pork and fish. Pantry, campaigns, price weighting, batching and freezer are enabled. Repeated breakfast and snack are disabled. The Sunday proposal is private, in Danish, with notification enabled.

Use the project's .NET 10 SDK, Node 24, locked frontend dependencies, local Docker image `mysql:8.4`, Chrome and `playwright-core` on the Node module path. Run from the isolated repository root in PowerShell.

```powershell
npm --prefix RecipeHub test -- --watch=false --browsers=ChromeHeadless --progress=false
dotnet test tests/RecipeHub.TranslationTests -c Release -p:PilotNet10=true
dotnet test tests/RecipeHub.AiTests -c Release -p:PilotNet10=true
./tests/RecipeHub.GroceryChecks/run.ps1 -Net10 -Automation
node tests/Deals/automation.cjs
./tests/RecipeHub.GroceryChecks/run.ps1 -Net10 -Studio
./tests/RecipeHub.GroceryChecks/run.ps1 -Net10 -Preferences
```

The preference suite builds the production frontend and embedded planner. It intercepts RecipeHub traffic in new Chrome contexts and routes it to a loopback API. It uses isolated MySQL, captured confirmation and proposal mail, fixture offers, browser geolocation overrides and a controlled clock. Each stage runs in a new process. The suite covers both account histories, missing location, invalid ranges, opt-in and opt-out, both proposal languages, email on and off, disabled SMTP, login persistence, scheduling across daylight saving time, approval, dismissal and desktop OAuth with revocation. Screenshots are written under `artifacts/assistant-r1` and excluded from publication.
