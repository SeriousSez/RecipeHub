# PROFILE-RELEASE1 operator notes

The deployment owner retains the single release lock. This revision includes COLLECTIONS1 `ca597b0`, PROFILE1 `b82f2b6` and PROFILE2 `288d463`. The [AUTOMATION1 run](https://github.com/SeriousSez/RecipeHub/actions/runs/52390766610) completed on 28 December 2026 at 21:44 UTC. The verified API, web package and master baseline is `e6ae90f6aeba2f5489d29b61df6272750c3bf801`. No correction commit was required. The release worktree is separate from ongoing work.

## Database gate

Only [upgrade.sql](upgrade.sql) is applicable to the verified starting point. Ignore the earlier milestone proposals. This file is the three EF batches after `20261228000400_AddAssistant`. SHA-256 is `3622229E3A381658D1B9AEEAA49A791BCB5D13DB5EEFEF177AF90EE810A315D3` over the LF file. Check the hash and all migration IDs before use.

| EF history | Change |
| --- | --- |
| 40 → 41 | `20261228193000_AddRecipeCollections` adds RecipeCollections, CollectionRecipes and PrivateRecipes |
| 41 → 42 | `20261228210000_AddProfileStudio` adds ProfileSites and ProfilePhotos |
| 42 → 43 | `20261228220000_AddProfileWebsites` adds nullable timestamps, archive, redirects, alt text and caption |

The encrypted post-AUTOMATION1 snapshot restored on isolated MySQL 8.4.13. All 33 original table definitions and logical row digests matched before and after the delta, excluding the three new history rows. The rehearsal checked the five empty tables, six cascading foreign keys, owner collation, nullable v2 fields and 43 migration IDs, including the existing history-only `20260824201117_MakeFridgeUserIdExplicit`. The private owner folder holds the checksums, encrypted snapshots and local verification tools. No user data, credentials or backup files belong in Git, CI artifacts or FTP payloads.

## Release sequence after final approval

1. Recheck master, live health, public web hashes and the exact database baseline. Stop on concurrent changes, any other writer or missing approval. Fast-forward the approved revision only. Verify push CI performed builds without maintenance or deployment. Verify the clean self-contained .NET 10 win-x86 and Angular packages, embedded planner, decoder notices, IIS rules, public handler and asset manifests.
2. Use the existing manual maintenance-only dispatch with the approved SHA. Verify the unique offline marker and absence of active writers. Preserve the existing signing key and any prior-key window, OAuth issuer and callback policy, assistant and Sunday settings, secrets, App_Data and logs. Confirm available space, database quotas and a compatible fallback package. Capture and verify a fresh encrypted consistent snapshot during maintenance. Retain the protected Windows user profile needed to decrypt it.
3. Reconcile all 40 EF IDs, physical schema and collation again. Apply the reviewed SQL once using the established owner connection with session variables enabled. Never run a full migration script or replay AddAssistant. Do not rely on transaction wrappers to undo MySQL DDL. Stop on errors, inspect physical objects and history, reconcile the partial batch manually and repeat the restore rehearsal before resuming. Never invent history rows. The application still refuses a pending schema.
4. Verify original digests plus the 43-entry history and expected new schema. Dispatch the SHA-gated API and web release. Confirm API identity, frontend bytes, redirects and 200/404/413 behavior through the actual hosting layer. Confirm cache headers, crawler source, sitemap, public photo revocation, bearer denials, settings and MCP discovery. Use controlled isolated accounts for authorized mutations. No public sample content or personal profile changes. Preserve existing weekly automation ownership and provider allowances.
5. The public IIS handler depends on the Windows .NET Framework 4.8 handler mapping, URL Rewrite and outbound HTTPS to the fixed API host. Verify deployment of both public.ashx and web.config. On API outage the public origin must return a temporary error. An HTML shell with status 200 for a missing profile fails acceptance. Check available host telemetry and any recycling before reopening. Website metadata cannot remove copies already captured by external preview services.

## Recovery

Before v2 writes, keep additional schema and history intact and prefer a compatible forward correction. If any v2 site, collection or withdrawal has been saved, do not switch to a reader that ignores private recipes or cannot read v2. Keep the affected routes offline. No destructive downgrade or mixed writers.

For a content mistake restore a known revision by its ID into the owner's private draft with the current version precondition. Inspect the result, hidden pages, references, aliases and media before a separate explicit publication. Restoration of a draft alone must never change the public version. Retention covers current, previous and eight older publications.

For storage recovery retain the failed state and intervening writes. Restore the last verified snapshot on an isolated database, validate every table digest and history ID, then reconcile subsequent writes and revocations under the deployment owner. Include all draft, published, previous, archive, redirect, timestamp and version columns, binary ProfilePhotos.Jpeg and RecipeCollections.Cover values, collection joins, PrivateRecipes, profiles and assistant records. Preserve SQL NULL separately from empty data. Use the binary-aware v2 backup and restore pair with HEX and UNHEX and the matching DPAPI account. The older text-only backup procedure cannot safely handle the new blobs. Validate references, hidden content, revision restore and old URLs using a compatible build before switching traffic.

## Runtime dependencies

Uploads now use [PhotoSauce.MagicScaler](https://github.com/saucecontrol/PhotoSauce) 0.15.0 with Windows Imaging Component. The MIT and third-party notices travel with the worker. Keep the host's Windows codecs patched. The qualified configuration is Windows x86. A non-Windows deployment would need separately qualified codecs. ImageSharp and AutoMapper are absent. Explicit service projections replace recursive mapping. The API and integration projects use MySqlConnector 2.6.1.

At preparation, both target graphs passed NuGet direct and transitive advisory scans and npm reported zero production findings. The full npm tree still includes build-tool advisories. Keep build inputs trusted, CI isolated and deployment secrets out of untrusted builds. Recheck dependency advisories at release time. Keep the Angular major upgrade separate from this release.
