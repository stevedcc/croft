# Brief 21a: the EF Core family moves from 11.0 RC 3 to 11.0.0 GA

Read AGENTS.md first and follow it. Load `migrate-dotnet10-to-dotnet11` (its EF Core 11 section)
and `writing-dotnet11-code` before you touch C#. One commit per item, with explicit paths
(`git commit -F <msg> -- <path>...`); TDD where there is behaviour to test, before/after evidence
for everything else. Every suite goes through `dev/with-suite-lock.sh`.

**Where you work:** the worktree `~/RiderProjects/croft-pr124`, branch `local-124`. Its head is
`5efa815`, a local merge of Renovate's PR #124 head `4a080c6` (`renovate/dotnet-platform`) with
`origin/main` `13a9665`. Commit on `local-124`. **Do not push** anything, open no PR, comment on no
issue: the controller pushes `local-124` to the Renovate branch after review.

This brief adds **no migration**. If anything below would need one, stop and report.

**CSP impact: none.** No MudBlazor or script change; `CspSnapshots.txt` stays byte-identical (the
Web suite checks it).

**Owner-visible outcome:** nothing a reader or the admin sees changes. Production runs EF Core
11.0.0, the Npgsql EF provider 11.0.0 and, through it, the **Npgsql 11.0.0** driver (a major, from
10.0.3). One operator-visible change: Npgsql 11 names a pool's `db.client.connection.pool.name`
metric tag after its Application Name (item 3).

## Facts (checked 2026-12-04)

- PR #124 (`gh pr view 124 -R stevedcc/croft`) moves `Microsoft.EntityFrameworkCore`,
  `.Design`, `.Relational`, `.Tools`, `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore`
  and `Npgsql.EntityFrameworkCore.PostgreSQL` from `11.0.0-rc.3(.26522.148)` to `11.0.0`,
  `Microsoft.Extensions.Http.Resilience` `11.0.0` → `11.0.1` and `Microsoft.NET.Test.Sdk`
  `18.11.0` → `18.12.0` (also in `dev/screenshot-gate/{capture,compare}`, which have no lock files
  and no EF or Npgsql reference). The PR regenerated all six `packages.lock.json` files.
- `dotnet-tools.json` already pins `dotnet-ef` `11.0.0` (`rollForward: false`): it matches the
  packages. (On `main` it has been ahead of the RC 3 packages since Renovate's `d16d655`.)
- **The split family.** The RC 3 provider depended on Npgsql 10.0.3; the GA provider depends on
  `Npgsql` `11.0.0` (and on EF Core `[11.0.0, 12.0.0)`, no longer an exact pin). The lock files on
  `5efa815` show it:
  - `src/Croft.Api`, `src/Croft.Web` and the three test projects resolve `Npgsql` **11.0.0**,
    but `Npgsql.OpenTelemetry` **10.0.3** (built against Npgsql 10);
  - `src/Croft.Shared`, which references only `Npgsql.OpenTelemetry` (`Croft.Shared.csproj:20`),
    resolves `Npgsql` **10.0.3** and compiles `MigrationRetry.cs`, `BackgroundJobLock.cs` and
    `CroftTelemetry.cs` against Npgsql 10, while the apps run them on 11.
  `Npgsql.OpenTelemetry` `11.0.0` is on NuGet (published 2026-11-20; depends on `Npgsql` `11.0.0`
  and `OpenTelemetry.API` `1.20.1`, Croft has 1.21.0).
- Why Renovate split it: `renovate.json5` groups `/^Npgsql\.EntityFrameworkCore/` with the .NET
  platform packages, but `Npgsql.OpenTelemetry` falls into the "NuGet packages" group, where 10→11
  is a major (Dependency Dashboard approval). Renovate config is **out of scope** (owner question).
- **PR #122** ("Update NuGet packages", `renovate/nuget-packages`, open, not automerging: it has
  minors) moves `Npgsql.OpenTelemetry` 10.0.3 → 10.0.4, among others. Reconciliation: this brief
  moves it to 11.0.0. When #124 merges first, Renovate rebases #122 on its next run and drops the
  `Npgsql.OpenTelemetry` line (11.0.0 is newer than 10.0.4; Renovate never downgrades). If #122
  merges first, `local-124` conflicts on `Croft.Shared.csproj:20` and the lock files: keep 11.0.0
  and regenerate the lock files with a restore (never hand-merge a lock file). Nothing in this brief
  touches #122.
- The images: `origin/main` `13a9665` (Renovate, automerged) moved both Dockerfiles' `sdk:11.0` and
  `aspnet:11.0` digests. They are rebuilds of the same versions (`DOTNET_SDK_VERSION=11.0.100`,
  `ASPNET_VERSION=11.0.0`, read with `skopeo inspect --config` on 2026-12-04), so W-082, W-088 and
  W-104 (the entries walked on every SDK or image update) are not part of this walk;
  `Category=Container` builds both images.
- Model drift, checked on `5efa815` (both report "No changes have been made to the model since the
  last migration.", exit 0); item 2 re-runs it after your change.
- SDK: `global.json` `11.0.100`; `export DOTNET_ROOT=$HOME/dotnet PATH=$HOME/dotnet:$PATH` if
  `dotnet --version` is not 11.0.1xx.

## Item 1: Npgsql.OpenTelemetry 11.0.0, one Npgsql in every lock file

1. `src/Croft.Shared/Croft.Shared.csproj:20`: `Version="10.0.3"` → `Version="11.0.0"`.
2. Check every csproj for a Npgsql or EF package left behind:
   `git ls-files '*.csproj' | xargs grep -n 'Npgsql\|EntityFrameworkCore\|DataProtection'`.
   Expected: no other change (the rest is 11.0.0 from PR #124). If you find one, move it too and
   list it in the message.
3. Regenerate the lock files the way this repo does: a local restore updates them
   (`Directory.Build.props:16-26`: only CI restores in locked mode):
   `dotnet restore Croft.slnx`. Then prove they match: `dotnet restore Croft.slnx --locked-mode`
   exits 0 (this is what CI's `CI=true` restore enforces).
4. Evidence for the message, from the lock files: every one of the six resolves `Npgsql` 11.0.0 and
   `Npgsql.OpenTelemetry` 11.0.0, and no package resolves to an `11.0.0-rc` version:
   ```bash
   for f in $(git ls-files '*packages.lock.json'); do python3 -I -c 'import json,sys; d=json.load(open(sys.argv[1]))["dependencies"]["net11.0"]; print(sys.argv[1], d["Npgsql"]["resolved"], d["Npgsql.OpenTelemetry"]["resolved"], [k for k, v in d.items() if "-rc" in v.get("resolved", "")])' "$f"; done
   ```
   Expected per line: `11.0.0 11.0.0 []`. Paste the six lines.
5. `dotnet tool restore && dotnet tool run dotnet-ef --version`: prints `11.0.0` (paste it).
6. `dotnet build Croft.slnx -warnaserror`: 0 warnings, 0 errors.

Tests: the full suites (see "Suites" below: API, Web, E2E, `Category=Container`,
`Category=ReadyToRun`), once, after this change and before the commit. A package change that
touches `src/Croft.Web` and the images needs all of them.

Commit (paths: `src/Croft.Shared/Croft.Shared.csproj` and the six lock files that changed):
"21a item 1: Npgsql.OpenTelemetry 11.0.0, so the driver is Npgsql 11.0.0 everywhere (#124)". The
message says why (the split family above, with the before/after lock lines) and how #122 is
reconciled (one sentence, as in Facts).

## Item 2: no model drift (no commit)

After item 1:

```bash
ConnectionStrings__BlogDb="Host=localhost;Database=design_time_only" \
  dotnet tool run dotnet-ef migrations has-pending-model-changes -p src/Croft.Api -s src/Croft.Api
dotnet tool run dotnet-ef migrations has-pending-model-changes -p src/Croft.Web -s src/Croft.Web
```

The API's design-time host needs a `BlogDb` connection string to build (it never connects for
this command; without it the command fails with "Connection string 'BlogDb' is not configured");
the Web project has `CroftWebDbContextFactory`. Both must print "No changes have been made to the
model since the last migration." and exit 0. **If either reports changes, stop and report** with
the output: no migration in this brief. Paste both outputs in your report and in item 4's commit
message (the W-028 and W-032 notes refer to them).

## Item 3: the breaking-change walk (EF Core 11 GA, EFCore.PG 11, Npgsql 11)

Read, and cite in the commit message:
- Npgsql 11.0 release notes, "Breaking changes": <https://www.npgsql.org/doc/release-notes/11.0.html>
- EFCore.PG 11.0 release notes, "Breaking changes": <https://www.npgsql.org/efcore/release-notes/11.0.html>
- EF Core 11 breaking changes (<https://learn.microsoft.com/ef/core/what-is-new/ef-core-11.0/breaking-changes>):
  only what changed after RC 3 matters here (RC 2 was walked in brief 16a); say which entries are
  new since RC 3, if any.

For each breaking change say in the message "applies / does not apply, because …", with the file
where it applies. What I found (confirm each; the grep is the evidence):

| Change | Croft | Expected verdict |
|---|---|---|
| Npgsql: `Npgsql.DependencyInjection` merged into Npgsql | not referenced (no `AddNpgsqlDataSource`) | does not apply |
| Npgsql: multiplexing removed (`Multiplexing`, `Write Coalescing Buffer Threshold Bytes`) | not in `src`, `tests`, `k8s`, `dev`; production connection strings live outside this repo (owner question) | does not apply here |
| Npgsql: large-object APIs removed | not used | does not apply |
| Npgsql: Application Name becomes the pool metric tag | `BlogDbConnectionString` sets `croft-api-read` on the read replica's pool; the cache listener sets `croft-cache-listener` but has no pool; no test asserts `db.client.connection.pool.name` | applies: dashboards only (owner question); record in W-054's note |
| EFCore.PG: `NpgsqlServiceCollectionExtensions` renamed | not referenced by name | does not apply |
| EFCore.PG: PostgreSQL 16 targeted by default | compose and production run Postgres 18; no `SetPostgresVersion` | does not apply (item 2 shows no model change) |
| EFCore.PG: transient failures no longer wrapped in `InvalidOperationException` by the default strategy | `MigrationRetry.IsTransient` walks the inner-exception chain, so both shapes classify; its doc comment says EF wraps them | applies to a comment; see below |
| EFCore.PG: 40001/40P01 in `SaveChanges` become `DbUpdateConcurrencyException` | `DiscussionService.cs:154` and `SocialAvatarService.cs:152` catch `DbUpdateException` for 23505 only (`DbUpdateConcurrencyException` derives from it; 23505 unchanged); nothing catches serialization failures or deadlocks | does not apply |
| EFCore.PG: initial migration rollback drops model-level objects; collation annotation keys with quotes | no `Down` of the initial migration is run; no collation in the snapshots | does not apply |

**The one test (red is not expected; this pins EF 11's real shape).** `MigrationRetryTests` only
builds the wrapped shape by hand (`Wrapped()`, "the shape production logged" on EF 10/RC). Add to
`tests/Croft.Api.Tests/MigrationRetryTests.cs`:
`ARefusedConnection_AsEfCore11ReportsIt_IsTransient`: take a free loopback port (start a
`TcpListener` on `IPAddress.Loopback`, port 0, read the port, stop it), build a `BlogDbContext` with
`UseNpgsql($"Host=127.0.0.1;Port={port};Database=x;Username=x;Password=x;Timeout=5")`, catch the
exception from `Database.MigrateAsync()` (assert it throws, with `Assert.ThrowsAnyAsync<Exception>`),
and assert `MigrationRetry.IsTransient(exception)` is true, with a `because` that names the observed
outer type. Write the observed shape (outer type, inner chain) in the commit message.
Break-it-once: remove the `NpgsqlException { IsTransient: true }` arm from `IsTransient`; the new
test must fail; revert.

Then correct the doc comment of `MigrationRetry.IsTransient` (`src/Croft.Shared/MigrationRetry.cs:41-48`)
to what you observed: if EF 11 throws the `NpgsqlException` unwrapped, say so, and say the chain is
still walked because other wrappers (a retrying strategy, `DbUpdateException`) carry it as an inner
exception. Change no code in `MigrationRetry.cs` and no existing assertion.

Tests: the new test (red/green loop with `--filter "FullyQualifiedName~MigrationRetryTests"`),
then API and Web suites and `Category=Container` (AGENTS.md: any change to
`Croft.Shared/MigrationRetry.cs`). No E2E for this item (nothing the browser sees).

Commit (paths: `src/Croft.Shared/MigrationRetry.cs`, `tests/Croft.Api.Tests/MigrationRetryTests.cs`):
"21a item 3: breaking-change walk for EF Core 11 GA, EFCore.PG 11 and Npgsql 11". The message
holds the table above with your verdicts, the observed exception shape, and the break-it-once.

## Item 4: the workaround register walk, "Written against" and AGENTS.md

Walk every entry whose "Upgrade check" names EF Core, EF migrations, Npgsql,
DataProtection.EntityFrameworkCore, OpenTelemetry instrumentation (Npgsql.OpenTelemetry moved a
major) or the resilience handler. **Every removal below is a probe: revert it before the next
one**, and `git diff -- src tests` must be empty before you edit `docs/workarounds.md`.

Append to the end of each entry's "Upgrade check" bullet, after the existing notes:
`**Re-checked on EF Core 11.0 GA (21a):** still needed: <what you removed and what failed, or which tests pass>.`
(The same sentence shape as the 16a notes.)

| Entry | What to run | Removal probe |
|---|---|---|
| W-021 migration-chain advisory lock | Api `ConcurrentMigrationTests`, Web `ConcurrentWebMigrationTests`, Web `BackgroundJobLockTests` | both `MigrationRunner`s (`src/Croft.Api/Services/MigrationRunner.cs`, `src/Croft.Web/Services/MigrationRunner.cs`) call `MigrateAsync` directly: both Concurrent* classes must fail (16a saw 42701 and 42P07); quote the errors. **If either passes, stop and report**: retiring W-021 is the owner's call (production migrations) |
| W-022 LISTEN/NOTIFY listener (Npgsql major, 10.0.3 → 11.0.0) | Api `PublicReadCacheTests`, `ReadReplicaRoutingTests`, `CacheListenerConnectionStringTests` | none (the design is the workaround); the note says the Npgsql 11 release notes name no `Notification` or `WaitAsync` change |
| W-028 Data Protection key entity | Web `DataProtectionKeysTests`, `DataProtectionKeyImportTests`, `SharedDataProtectionKeysTests` | none; the note cites item 2's Web output (no pending model changes) |
| W-029 `HasSentinel` | Api `TagsControllerTests`, `ContentExportTests.Export_WritesEveryFieldOfThePublishedPost_WithRelationsByStableKey` | none (retiring changes the model: a migration, out of scope) |
| W-030 microsecond truncation | Api `ScheduledPublisherTests` | remove the `now.AddTicks(-(now.Ticks % 10))` truncation in `ScheduledPublisherHostedService.PublishDuePostsAsync`, run the class, write down which case fails (or that none does, and then keep it and say so: stop short of retiring) |
| W-031 page-view `ON CONFLICT DO NOTHING` | Api `AnalyticsControllerTests` | none; the note says whether EF Core 11 GA has an upsert API (expected: no) |
| W-032 token store upsert | Web `SharedSessionStoreTests`, `SharedSessionRefreshTests` | none; cite item 2's Web output |
| W-033 hand-written partial indexes | Api `PostPartialIndexTests`, `PublicPageQueryBaselineTests` | none; check that `PostStatus`/`PostKind` integers still match the filters |
| W-035 meter names (the `"Npgsql"` meter and source) | Web `BlazorTelemetryTests`, Api `ApiTelemetryTests`, Web `WebTelemetryTests`, Api `TraceCompositionTests` | none |
| W-050 post-count filter before projecting | Api `CategoriesControllerTests` | the DTO-level form (`Select(new CategoryDto(...)).Where(d => d.PostCount > 0).OrderByDescending(d => d.PostCount)`): `CategoriesControllerTests.ListCategories_WithTop_ReturnsInUseCategoriesByPublishedPostCount` must fail (500). If it passes, retire W-050 (below) |
| W-054 pool cap and auto-prepare (Npgsql major) | Api `ConnectionPoolSettingsTests`, `ReadReplicaRoutingTests` | none; the note adds the pool-tag change: "Npgsql 11 tags a pool's `db.client.connection.pool.name` with its Application Name when the data source has no explicit name (#6533): the read pool reports `croft-api-read`"; not re-measured under load |
| W-059 `Migration.Up` by reflection | Api `MigrationContractGuardTests` | none |
| W-060 interceptors on EF/Npgsql command text | Api `ConcurrentMigrationTests`, Web `ConcurrentWebMigrationTests`, Web `SharedSessionRefreshTests`, Api `ScheduledPublisherTests` | none |
| W-080 telemetry waits (OpenTelemetry: Npgsql.OpenTelemetry 10 → 11) | Api `ApiTelemetryTests`, Web `WebTelemetryTests` | none |
| W-093 view-count upsert | Api `PostViewCountsTests` | none; same EF-upsert sentence as W-031 |
| W-100 resilience retry rejects 0 (Http.Resilience 11.0.0 → 11.0.1) | Api `SocialClientsTests` | in `SocialHttp.AddSocialClients` set `MaxRetryAttempts = 0` and drop the always-false `ShouldHandle`: expected `OptionsValidationException` on the first `CreateClient` (quote it). If 11.0.1 accepts 0 and `AFailingAnswer_IsNotRetried_TheScheduleRetries` and `ANetworkError_IsNotRetried` pass, retire W-100 (below) |
| W-102 hashtags through a value converter | Api `TagsControllerTests.UpdateTag_HashtagsOnlyChange_ShowsInTheAnonymousCachedRead` | none: kept for 16a's reason (the JSON shape and a migration make it a design change); say so |

Run each row with `dev/with-suite-lock.sh dotnet test tests/<project> --no-build --filter "FullyQualifiedName~<Class>"`
(rebuild after each probe edit and after each revert).

**Retiring** (only W-050 and W-100 may be retired in this brief, and only when the probe says so),
per the register: delete the compensating code and both marker lines, delete the entry, add a
line under "Retired" (`- W-NNN: <what it was> was retired in brief 21a (EF Core 11.0 GA): <why,
with the test that passes without it>.`), the ID is never reused; `WorkaroundRegisterTests` and the
named test pass. One commit per retired entry, before the notes commit. Any other entry whose probe
says "not needed": keep it, write what you saw in its note, and list it in the report.

Entries not in the table name no package this brief moves; they are covered by the full suites
passing. Then the header and the two version statements:

1. `docs/workarounds.md:18-23`, the "Written against" sentence, becomes (keep the rest of the
   paragraph as it is; versions other than these are not this brief's to restate, see Out of scope):
   > .NET 11.0.0 (SDK 11.0.100, `aspnet`/`sdk` images 11.0.0) with the EF Core family on 11.0.0
   > (EF Core, Relational, Design, Tools, `dotnet-ef`, DataProtection.EntityFrameworkCore and
   > Npgsql.EntityFrameworkCore.PostgreSQL), Npgsql 11.0.0 (the driver, through the EF provider),
   > Npgsql.OpenTelemetry 11.0.0, Microsoft.Extensions.Http.Resilience 11.0.1, MudBlazor 9.11.0,
   > Markdig 1.5.0, Playwright 1.64.1, Testcontainers 4.16.0, bUnit 2.12.5, xunit.v3 4.0.2 (the
   > `xunit.v3.mtp-off` package, runner 4.0.1), NUnit 5.0.0 (NUnit3TestAdapter 6.3.1),
   > Microsoft.NET.Test.Sdk 18.12.0, Postgres 18.

   If the lock files resolve a different Npgsql than 11.0.0, write the resolved version.
2. Same paragraph, append after "…covered by the full suites passing on GA.":
   > The move of the EF Core family from 11.0 RC 3 to 11.0.0 GA (brief 21a, 2026-12) also took the
   > Npgsql driver from 10.0.3 to 11.0.0 (the GA provider depends on it) and re-ran every entry
   > whose upgrade check names EF Core, EF migrations, Npgsql, DataProtection.EntityFrameworkCore,
   > OpenTelemetry or the resilience handler (W-021, W-022, W-028, W-029, W-030, W-031, W-032,
   > W-033, W-035, W-050, W-054, W-059, W-060, W-080, W-093, W-100, W-102; see their "Re-checked
   > on EF Core 11.0 GA (21a)" notes); the rest are covered by the full suites passing on it.

   Drop any retired ID from that list.
3. `AGENTS.md:6` becomes:
   > .NET 11 (GA: SDK 11.0.100, ASP.NET Core and the EF Core family — EF Core, Design, Tools,
   > `dotnet-ef`, DataProtection.EntityFrameworkCore — on 11.0.0, with
   > Npgsql.EntityFrameworkCore.PostgreSQL, Npgsql and Npgsql.OpenTelemetry 11.0.0), PostgreSQL 18.

   (One line in the file, as now.)

Tests: Web `WorkaroundRegisterTests`, plus every class in the table (already run above).

Commit (paths: `docs/workarounds.md`, `AGENTS.md`): "21a item 4: register re-checked on EF Core
11.0 GA and Npgsql 11; Written against and AGENTS.md versions". The message lists each probe and
its result, and item 2's two outputs.

## Suites

Item 1 runs all of these once before its commit; after the last commit run them all once more
(the final run). Record each verbatim summary line (and, for E2E, the line of each of the three
passes) in your report.

```bash
dotnet build Croft.slnx
dev/with-suite-lock.sh dotnet test tests/Croft.Api.Tests --no-build
dev/with-suite-lock.sh dotnet test tests/Croft.Web.Tests --no-build
dev/with-suite-lock.sh dotnet test tests/Croft.Api.Tests --no-build --filter "Category=Container"
dev/with-suite-lock.sh dotnet test tests/Croft.Api.Tests --no-build --filter "Category=ReadyToRun"
dev/run-e2e.sh   # default instances 1..3, plus its DefaultBranding and OutputCache passes
```

Use the `test-runner` subagent if one is available (AGENTS.md "Test cadence"). A failing test:
`systematic-debugging`, root cause first; a failure you cannot explain with the packages this
brief moves is a stop-and-report, not a workaround.

## Commit plan

All on `local-124`, explicit paths, `git diff --cached --stat` checked before each commit, no
pushes:
1. item 1: `Croft.Shared.csproj` + lock files;
2. item 3: `MigrationRetry.cs` comment + `MigrationRetryTests.cs`;
3. only if a probe says so: one commit per retired W-050 / W-100;
4. item 4: `docs/workarounds.md` + `AGENTS.md`.

Item 2 has no commit. End with `git status --short` clean apart from files you did not create, and
no probe left in the tree.

## Out of scope

- Any migration; replacing W-102's converter; retiring W-021 or any entry other than W-050/W-100.
- `renovate.json5` (grouping `Npgsql.OpenTelemetry` with the platform packages is an owner question).
- PR #122, and every package it moves.
- The other stale versions in "Written against" (the csproj files have MudBlazor 9.12.0, Markdig
  1.6.0, bUnit 2.15.2, xunit.v3 4.0.3; nobody walked the register for those Renovate merges): not
  restated here, because restating them would claim a walk that did not happen.
- Pushing, the PR, a release tag, the cluster.
