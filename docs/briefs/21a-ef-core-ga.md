# Brief 21a: the EF Core family moves from 11.0 RC 3 to 11.0.0 GA

Read AGENTS.md first and follow it. Load `migrate-dotnet10-to-dotnet11` (its EF Core 11 section)
and `writing-dotnet11-code` before you touch C#. One commit per item, with explicit paths
(`git commit -F <msg> -- <path>...`); TDD where there is behaviour to test, before/after evidence
for everything else. Every suite goes through `dev/with-suite-lock.sh`, and you run every suite
yourself, in the foreground (never through a subagent or in the background).

**Where you work:** the worktree `~/RiderProjects/croft-pr124`, branch `local-124`. Its head is
`26d9b0c`: `5efa815` (a local merge of Renovate's PR #124 head `4a080c6`, `renovate/dotnet-platform`,
with `origin/main` `13a9665`) merged with `origin/main` `9ddaae2` (v0.8.0, brief 20a: page views
counted on the server, W-044 retired; it touches no csproj, lock file or EF model, and no file
or line this brief cites before `docs/workarounds.md:394`). Commit on `local-124`. **Do not push** anything, open no PR, comment on no
issue: the controller pushes `local-124` to the Renovate branch after review.

This brief adds **no migration**. If anything below would need one, stop and report.

**CSP impact: none.** No MudBlazor or script change; `CspSnapshots.txt` stays byte-identical (the
Web suite checks it).

**Owner-visible outcome:** nothing a reader or the admin sees changes. Production runs EF Core
11.0.0, the Npgsql EF provider 11.0.0 and, through it, the **Npgsql 11.0.0** driver (a major, from
10.0.3). One operator-visible change: Npgsql 11 names a pool's `db.client.connection.pool.name`
metric tag after its Application Name; only the read replica's pool sets one (item 3). The
controller checked on 2026-12-04 that no dashboard in the deploy repos filters on that tag.
Production runs v0.7.18 or the newly tagged v0.8.0; both resolve EFCore.PG `11.0.0-rc.3` and
Npgsql 10.0.3 (their lock files), so the driver major and the tag change are this brief's.

Not this brief's, for the record: EFCore.PG stopped wrapping transient failures in an
`InvalidOperationException` ("An exception has been raised that is likely due to a transient
failure.") and started mapping 40001/40P01 to `DbUpdateConcurrencyException` in npgsql/efcore.pg
PR #3981 (merged 2026-10-16; `NpgsqlExecutionStrategy.cs` exists at tag `v10.0.0` and is gone at
`v11.0.0-rc.2`, `-rc.3` and `v11.0.0`). That changed the exception type logged with a 500 when the
RC 2 build replaced the EFCore.PG 10 one, not with 21a. Status codes never changed, and the error
log level is the same (`ApiExceptionHandler.cs:36-43`), so alerts on error logs fire as before;
nothing keys on the exception type (the controller checked on 2026-12-04: no alert rules exist
in the deploy repos, no `PrometheusRule` resource).

## Facts (checked 2026-12-04; base re-checked 2026-12-05 on `26d9b0c`)

- PR #124 (`gh pr view 124 -R stevedcc/croft`) moves `Microsoft.EntityFrameworkCore`,
  `.Design`, `.Relational`, `.Tools`, `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore`
  and `Npgsql.EntityFrameworkCore.PostgreSQL` from `11.0.0-rc.3(.26522.148)` to `11.0.0`,
  `Microsoft.Extensions.Http.Resilience` `11.0.0` → `11.0.1` and `Microsoft.NET.Test.Sdk`
  `18.11.0` → `18.12.0` (also in `dev/screenshot-gate/{capture,compare}`, which are outside
  `Croft.slnx`, have no lock files and no EF or Npgsql reference). The PR regenerated all six
  `packages.lock.json` files; nothing beyond these packages and their transitives moved.
- `dotnet-tools.json` already pins `dotnet-ef` `11.0.0` (`rollForward: false`): it matches the
  packages. (On `main` it has been ahead of the RC 3 packages since Renovate's `d16d655`.)
- **The split family.** The RC 3 provider depended on Npgsql 10.0.3; the GA provider depends on
  `Npgsql` `11.0.0` (and on EF Core `[11.0.0, 12.0.0)`, no longer an exact pin). The lock files on
  `26d9b0c` (and `5efa815`) show it:
  - `src/Croft.Api`, `src/Croft.Web` and the three test projects resolve `Npgsql` **11.0.0**,
    but `Npgsql.OpenTelemetry` **10.0.3** (built against Npgsql 10);
  - `src/Croft.Shared`, which references only `Npgsql.OpenTelemetry` (`Croft.Shared.csproj:20`),
    resolves `Npgsql` **10.0.3** and compiles `MigrationRetry.cs`, `BackgroundJobLock.cs` and
    `CroftTelemetry.cs` against Npgsql 10, while the apps run them on 11.
  `Npgsql.OpenTelemetry` `11.0.0` is on NuGet (published 2026-11-20; depends on `Npgsql` `11.0.0`
  and `OpenTelemetry.API` `1.20.1`, Croft has 1.21.0). (`Npgsql` 11.0.0's nuspec also lists
  `Microsoft.Extensions.DependencyInjection.Abstractions` and `.Logging.Abstractions`; they come
  from the shared framework, so no lock file records them: `Npgsql` 11.0.0 already sits in five
  lock files with no `dependencies` block.)
- Why Renovate split it: `renovate.json5` groups `/^Npgsql\.EntityFrameworkCore/` with the .NET
  platform packages, but `Npgsql.OpenTelemetry` falls into the "NuGet packages" group, where 10→11
  is a major (Dependency Dashboard approval). Fixing the grouping is follow-up **#141**, out of scope.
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
- Connection strings: no `Multiplexing`, `Write Coalescing Buffer Threshold Bytes`,
  `NpgsqlDataSource` or `AddNpgsqlDataSource` in `src`, `tests`, `k8s`, `dev`, `compose.yaml` or
  `.env.example`; the controller checked on 2026-12-04 that no production connection string sets
  the two removed keywords. The k8s base's primary string (`k8s/api-deployment.yaml:114`) sets no
  Application Name.
- Model drift, checked on `5efa815` and again on `26d9b0c` (both contexts report "No changes have been made to the model since the
  last migration.", exit 0); item 2 re-runs it after your change.
- SDK: `global.json` `11.0.100`; `export DOTNET_ROOT=$HOME/dotnet PATH=$HOME/dotnet:$PATH` if
  `dotnet --version` is not 11.0.1xx. `CI` must be unset in your shell (`unset CI`): with
  `CI=true`, `Directory.Build.props` makes every restore a locked one and item 1's regeneration
  fails.

## Item 1: Npgsql.OpenTelemetry 11.0.0, one Npgsql in every lock file

1. `src/Croft.Shared/Croft.Shared.csproj:20`: `Version="10.0.3"` → `Version="11.0.0"`.
2. Check every csproj for a Npgsql or EF package left behind:
   `git ls-files '*.csproj' | xargs grep -n 'Npgsql\|EntityFrameworkCore\|DataProtection'`.
   Expected: no other change (the rest is 11.0.0 from PR #124). If you find one, stop and report.
3. Regenerate the lock files the way this repo does: a local restore updates them
   (`Directory.Build.props:16-26`: only CI restores in locked mode):
   `unset CI; dotnet restore Croft.slnx`. Then prove they match:
   `dotnet restore Croft.slnx --locked-mode` exits 0 (what CI's `CI=true` restore enforces).
4. **The exact lock diff.** The brief's author regenerated the locks in a throwaway worktree, from
   `5efa815` on 2026-12-04 and again from `26d9b0c` on 2026-12-05, with the same result: the diff
   is exactly this, 32 insertions and 32 deletions in six files (`git diff HEAD --stat --
   '*packages.lock.json'`, which also counts staged changes, prints in its number column
   `src/Croft.Shared/packages.lock.json | 14`, `| 10` for each of the other five, and
   `6 files changed, 32 insertions(+), 32 deletions(-)`):
   - `src/Croft.Shared/packages.lock.json`: the direct `Npgsql.OpenTelemetry` entry (`requested`
     `[10.0.3, )` → `[11.0.0, )`, `resolved` 10.0.3 → 11.0.0, `contentHash` →
     `xbT0d/23D+HlJY0rICf8m83mf8G3ye/xD8rs28YHWlPgac+36C9pVHnEhWt2Wqixzdwaz/n6pJhioa2vgSgQag==`, `dependencies`: `Npgsql` 10.0.3 → 11.0.0, `OpenTelemetry.API`
     1.15.3 → 1.20.1); the transitive `Npgsql` entry (`resolved` 10.0.3 → 11.0.0, `contentHash` →
     `ozQ8GJcEAiW6XSKz2RUpdJDvM4l380BdHx/MRB7QJHL2cTH/0js7f/cisCaYMrZvVUj4/HIW80UjXxI+ikQQzQ==`,
     the `Npgsql` hash the other five lock files already carry; check that it equals theirs).
   - `src/Croft.Api`, `src/Croft.Web`, `tests/Croft.Api.Tests`, `tests/Croft.Web.E2E`,
     `tests/Croft.Web.Tests`: the transitive `Npgsql.OpenTelemetry` entry (`resolved`,
     `contentHash` and its two `dependencies` lines, as above) and, in the `croft.shared` project
     entry, `"Npgsql.OpenTelemetry": "[10.0.3, )"` → `"[11.0.0, )"`.

   No key is added or removed in any lock file. **Any other changed line is a stop and report.**
   Paste that `git diff HEAD --stat` output and the full diff of
   `src/Croft.Shared/packages.lock.json` in the commit message.
5. Evidence for the message: every one of the six lock files resolves `Npgsql` 11.0.0 and
   `Npgsql.OpenTelemetry` 11.0.0, and no package resolves to an `11.0.0-rc` version (`python3`,
   or any equivalent JSON reader):
   ```bash
   for f in $(git ls-files '*packages.lock.json'); do python3 -I -c 'import json,sys; d=json.load(open(sys.argv[1]))["dependencies"]["net11.0"]; print(sys.argv[1], d["Npgsql"]["resolved"], d["Npgsql.OpenTelemetry"]["resolved"], [k for k, v in d.items() if "-rc" in v.get("resolved", "")])' "$f"; done
   ```
   Before (on `26d9b0c`): Shared `10.0.3 10.0.3 []`, the other five `11.0.0 10.0.3 []`. Expected
   after, per line: `11.0.0 11.0.0 []`. Paste both sets of six lines.
6. `dotnet tool restore && dotnet tool run dotnet-ef --version`: prints `11.0.0` (paste it).
7. `dotnet build Croft.slnx -warnaserror`: 0 warnings, 0 errors.

Tests: the full suites (see "Suites": API, Web, E2E, `Category=Container`, `Category=ReadyToRun`),
once, after this change and before the commit. Then, still before the commit, run
`dotnet restore Croft.slnx --locked-mode` and `git status --short` again: the suites must not have
changed a lock file or left anything behind.

Commit (paths: `src/Croft.Shared/Croft.Shared.csproj` and the lock files that changed):
"21a item 1: Npgsql.OpenTelemetry 11.0.0, so the driver is Npgsql 11.0.0 everywhere (#124)". The
message says why (the split family, with the before/after lock lines and the exact diff) and how
#122 is reconciled (one sentence, as in Facts).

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
  (four entries).
- EFCore.PG 11.0 release notes, "Breaking changes": <https://www.npgsql.org/efcore/release-notes/11.0.html>
  (five entries).
- EF Core 11 breaking changes: <https://learn.microsoft.com/ef/core/what-is-new/ef-core-11.0/breaking-changes>.
  The page carries no dates. To tell which entries were **added to the page after RC 3**, read
  the history of its source file (`entity-framework/core/what-is-new/ef-core-11.0/breaking-changes.md`
  in `dotnet/EntityFramework.Docs`, e.g. `gh api 'repos/dotnet/EntityFramework.Docs/commits?path=entity-framework/core/what-is-new/ef-core-11.0/breaking-changes.md'`)
  for commits after RC 3 was published on nuget.org (EF Core `11.0.0-rc.3.26522.148`: 2026-10-25;
  EFCore.PG `11.0.0-rc.3`: 2026-10-28). Expected: two commits, 2026-11-17 (#5528) and 2026-11-23
  (#5535); the one before them is from 2026-08-10. This dates the documentation, not the code:
  date each behaviour by the efcore PR or issue the entry cites. Both behaviours predate RC 3
  (dotnet/efcore#38446 merged 2026-06-19; #36066 shipped in Preview 3 and shows in Croft's
  migration of 2026-10-24). Confirm or correct, and say it that way in the commit message.

For each breaking change say in the message "applies / does not apply, because …", with the file
where it applies. The expected verdicts (confirm each; the grep or file:line is the evidence):

| Change | Croft | Expected verdict |
|---|---|---|
| Npgsql: `Npgsql.DependencyInjection` merged into Npgsql | not referenced (no `AddNpgsqlDataSource`, no `NpgsqlDataSource`) | does not apply |
| Npgsql: multiplexing removed (`Multiplexing`, `Write Coalescing Buffer Threshold Bytes`) | in no string in this repo, and in no production string (controller, 2026-12-04). Had one carried them, `new NpgsqlConnectionStringBuilder(baseString)` (`BlogDbConnectionString.cs:32`) would throw at start-up on new pods: loud, not silent | does not apply |
| Npgsql: large-object APIs removed | not used | does not apply |
| Npgsql: Application Name becomes the pool metric tag (#6533) | `BlogDbConnectionString.cs:54` sets `croft-api-read` on the read replica's pool; the k8s primary string sets none; the cache listener sets `croft-cache-listener` with `Pooling = false` (`CacheListenerService.cs:153`), so no pool; no test asserts `db.client.connection.pool.name`; no dashboard filters it (controller) | applies to the read pool's tag only; record in W-054's note |
| EFCore.PG: `NpgsqlServiceCollectionExtensions` renamed | not referenced by name | does not apply |
| EFCore.PG: PostgreSQL 16 targeted by default | compose and production run Postgres 18; no `SetPostgresVersion` | does not apply (item 2 shows no model change) |
| EFCore.PG: transient failures no longer wrapped in `InvalidOperationException` by the default strategy | `MigrationRetry.IsTransient` walks the inner-exception chain, so both shapes classify; its doc comment says EF wraps them. The change itself landed in `11.0.0-rc.2` (PR #3981, see "Owner-visible outcome"), so production on RC 3 already has it | applies to the comment only (see the test below); no code catches the wrapper |
| EFCore.PG: 40001/40P01 in `SaveChanges` become `DbUpdateConcurrencyException` | `DiscussionService.cs:154`, `SocialAvatarService.cs:152` and `ApiExceptionHandler.cs:25-34` handle 23505 only (`DbUpdateConcurrencyException` derives from `DbUpdateException`; 23505 unchanged); everything else stays a 500. This change also came with PR #3981 in `11.0.0-rc.2`, so production on RC 3 already has it | does not apply |
| EFCore.PG: initial migration rollback drops model-level objects; collation annotation keys with quotes | no `Down` of the initial migration is run; no collation in any migration or snapshot | does not apply |
| EF Core 11 (added to the page after RC 3, docs commit 2026-11-23; behaviour since Preview 3, dotnet/efcore#36066): scaffolded migration class names include the migration ID | already in effect: `20261024162314_DotNet11Snapshot.cs:8` declares `_20261024162314_DotNet11Snapshot`; `.editorconfig:42-43` marks `**/Migrations/*.cs` generated; `MigrationContractGuard.cs:39` reads the `[Migration]` id | applies to the tooling only; no change in 21a |
| EF Core 11 (added to the page after RC 3, docs commit 2026-11-17; behaviour since dotnet/efcore#38446, merged 2026-06-19): one owned instance on two navigations throws | no `OwnsOne`/`OwnsMany`/owned `ToJson()` in `src` | does not apply |
| EF Core 11: split queries throw `DbQueryConcurrencyException` on concurrent modification | `ContentExporter.cs:61` uses `AsSplitQuery()` inside one `RepeatableRead` transaction (`:54`), so its statements share a snapshot and the exception cannot arise; `ContentExportTests.Export_ReadsAConsistentSnapshot_IgnoringRowsCommittedWhileItRuns` covers it | does not apply |
| EF Core 11: `Property` no longer configures primitive collections | `TagConfiguration.cs:15` and `CategoryConfiguration.cs:16` map `Hashtags` with `Property(...).HasHashtagsColumn()`, a value-converted scalar (W-102), as intended; already in effect on RC 3; item 2 shows no drift | does not apply |
| EF Core 11: every other entry (Cosmos, SQL Server, SqlClient, SQLite, `MigrationsNotFound`, owned-JSON obsoletion, …) | provider not used / both contexts have migrations / no owned JSON | does not apply (one line each) |

Add one sentence on the rolling deploy: during the window, old pods (v0.7.18 or v0.8.0: EFCore.PG
RC 3, Npgsql 10.0.3) and new pods (GA, Npgsql 11.0.0) share the schema (no migration). The one
observable difference is the read pool's metric tag (new pods tag it `croft-api-read`); the
exception shapes are the same on both (both builds have PR #3981).

**The one test.** `MigrationRetryTests` only builds the wrapped shape by hand (`Wrapped()`). Add to
`tests/Croft.Api.Tests/MigrationRetryTests.cs`:
`ARefusedConnection_AsEfCore11ReportsIt_IsTransient`:
1. take a free loopback port (start a `TcpListener` on `IPAddress.Loopback`, port 0, read the
   port, stop it);
2. build a `BlogDbContext` with
   `UseNpgsql($"Host=127.0.0.1;Port={port};Database=x;Username=x;Password=x;Timeout=5")`;
3. capture the exception `Database.MigrateAsync()` throws;
4. **assert the shape**: the outer exception's exact type and its first inner exception's exact
   type, with `.Should().BeOfType<…>()` (Npgsql 11's source throws a refused connection as
   `NpgsqlException` with the `SocketException` inner, `Internal/NpgsqlConnector.cs`; EFCore.PG 11
   has no wrapping execution strategy any more). Assert what you observe and write the full chain
   in the commit message; if the outer type is not `NpgsqlException`, also report it, because it
   contradicts the release note the message cites;
5. assert `MigrationRetry.IsTransient(exception)` is true.

The test is expected to pass at once (it pins EF 11's real shape; there is no red phase). **If
`IsTransient` returns false for it, stop and report**: the `migrate` init containers would not
retry a database that is restarting, which is a production bug to decide on, not to patch here.

Break-it-once: replace `IsTransient`'s pattern with one that matches nothing (e.g. `return false;`
as its body). The new test and the existing
`TransientClassification_FollowsNpgsqlAndTheWrappedExceptionChain` must fail; revert. (Removing
only the `NpgsqlException { IsTransient: true }` arm is not a break **of the new test**: the
`SocketException` arm still matches the refused-connection chain. The existing test's 57P03 case
(`MigrationRetryTests.cs:118-119`, a `PostgresException` with no inner exception) does pin the
`NpgsqlException` arm. Keep both arms: the `NpgsqlException` arm is also the only one that
classifies a connection failure whose inner exception is an `IOException`.)

Comments, not code:
- The doc comment of `MigrationRetry.IsTransient` (`src/Croft.Shared/MigrationRetry.cs:42-48`)
  says EF's default execution strategy wraps transient failures. Rewrite it to what you
  **observed** (e.g. that EF Core 11 throws the `NpgsqlException` unwrapped, and that the chain is
  walked because the EF Core 10 / EFCore.PG 10 shape wrapped it). Name no other wrapper you have
  not observed.
- The comment above `Wrapped()` (`MigrationRetryTests.cs:24`, "The shape production logged") may be
  reworded to say it was the EF Core 10 / EFCore.PG 10 shape. Its assertions stay as they are; no existing
  assertion changes.

Tests: the new test with `--filter "FullyQualifiedName~MigrationRetryTests"`, then the API and Web
suites, `Category=Container` and `Category=ReadyToRun` (AGENTS.md: both after any change to
`Croft.Shared/MigrationRetry.cs`). No E2E for this item (nothing the browser sees).

Commit (paths: `src/Croft.Shared/MigrationRetry.cs`, `tests/Croft.Api.Tests/MigrationRetryTests.cs`):
"21a item 3: breaking-change walk for EF Core 11 GA, EFCore.PG 11 and Npgsql 11". The message holds
the table with your verdicts, how you dated the page entries added after RC 3 (and their
behaviour), the rolling-deploy sentence, the
observed exception chain, and the break-it-once.

## Item 4: the workaround register walk, "Written against" and AGENTS.md

Walk every entry whose "Upgrade check" or "Library" names EF Core, EF migrations, Npgsql,
DataProtection.EntityFrameworkCore, OpenTelemetry instrumentation (Npgsql.OpenTelemetry moved a
major) or the resilience handler: the 17 entries below (the set was checked against every
"Upgrade check" and "Library" line of the register). **Every removal below is a probe: revert it before the next one**; `git diff -- src
tests` must be empty before each probe and before you edit `docs/workarounds.md`. Rebuild after
each probe edit and after each revert.

Append to the end of each entry's "Upgrade check" bullet, after the existing notes:
`**Re-checked on EF Core 11.0 GA (21a):** still needed: <what you removed and what failed, or which tests pass>.`
(The same sentence shape as the 16a notes.)

| Entry | What to run | Removal probe |
|---|---|---|
| W-021 migration-chain advisory lock | Api `ConcurrentMigrationTests`, Web `ConcurrentWebMigrationTests` (the probe evidence); Web `BackgroundJobLockTests` (runs the lock primitive, which the probe leaves in place, so it is not probe evidence) | both `MigrationRunner`s (`src/Croft.Api/Services/MigrationRunner.cs`, `src/Croft.Web/Services/MigrationRunner.cs`) call `MigrateAsync` directly: both Concurrent* classes must fail (16a saw 42701 and 42P07); quote the errors and name the gate that held the runs: on the API side `RendezvousCommandInterceptor` (`ConcurrentMigrationTests.cs:25`: holds each run's first command until the other run's has arrived, keyed on the `DbContext`, not on command text), on the Web side `MidChainRendezvousInterceptor` (keyed on command text; W-060's marked file). Record those observations in the note; do not classify the API gate for or against W-060 (W-021's "see W-060" and W-060's "Fails without it" lines stay as they are). **If either passes**, see "If the W-021 probe passes" below (a pass means EF now serialises the chain, or the gates stopped matching; on the API side it may be scheduling; retiring W-021 is the owner's call) |
| W-022 LISTEN/NOTIFY listener (Npgsql major, 10.0.3 → 11.0.0) | Api `PublicReadCacheTests`, `ReadReplicaRoutingTests`, `CacheListenerConnectionStringTests`, `CacheListenerConnectTests` | none (the design is the workaround); the note says the Npgsql 11 release notes name no `Notification` or `WaitAsync` change |
| W-028 Data Protection key entity | Web `DataProtectionKeysTests`, `DataProtectionKeyImportTests`, `SharedDataProtectionKeysTests` | none; the note cites item 2's Web output (no pending model changes) |
| W-029 `HasSentinel` | Api `TagsControllerTests`, `ContentExportTests.Export_WritesEveryFieldOfThePublishedPost_WithRelationsByStableKey` | none (retiring changes the model: a migration, out of scope) |
| W-030 microsecond truncation | Api `ScheduledPublisherTests` | remove the `now.AddTicks(-(now.Ticks % 10))` truncation in `ScheduledPublisherHostedService.PublishDuePostsAsync` (`:88`), run the class, write down which case fails (or that none does; then keep it, say so in the note, and list it in the report) |
| W-031 page-view `ON CONFLICT DO NOTHING` | Api `AnalyticsControllerTests` | none; the note says EF Core 11 GA has no upsert API (check "What's new in EF Core 11") |
| W-032 token store upsert | Web `SharedSessionStoreTests`, `SharedSessionRefreshTests` | none; cite item 2's Web output |
| W-033 hand-written partial indexes | Api `PostPartialIndexTests`, `PublicPageQueryBaselineTests` | none; check that `PostStatus`/`PostKind` integers still match the filters |
| W-035 meter names (the `"Npgsql"` meter and source) | Web `BlazorTelemetryTests`, Api `ApiTelemetryTests`, Web `WebTelemetryTests`, Api `TraceCompositionTests` | none |
| W-050 post-count filter before projecting | Api `CategoriesControllerTests` | the DTO-level form in `CategoryService.LoadTopAsync`, with the same tie-break and limit (`Select(new CategoryDto(...)).Where(d => d.PostCount > 0).OrderByDescending(d => d.PostCount).ThenBy(d => d.Name).Take(take)`): `CategoriesControllerTests.ListCategories_WithTop_ReturnsInUseCategoriesByPublishedPostCount` must fail (500). If it passes, retire W-050 (below) |
| W-054 pool cap and auto-prepare (Npgsql major) | Api `ConnectionPoolSettingsTests`, `ReadReplicaRoutingTests` | none; the note adds, worded as release-note knowledge, not a measurement: "per the Npgsql 11 release notes (#6533), a pool's `db.client.connection.pool.name` is its Application Name when the data source has no explicit name, so the read pool reports `croft-api-read` (not observed)"; and "not re-measured under load". List the load re-measurement as open in your report |
| W-059 `Migration.Up` by reflection | Api `MigrationContractGuardTests` | none |
| W-060 interceptors on EF/Npgsql command text | Api `ConcurrentMigrationTests`, Web `ConcurrentWebMigrationTests`, Web `SharedSessionRefreshTests`, Api `ScheduledPublisherTests` | none of its own; the note cites the W-021 probe's Web result (`MidChainRendezvousInterceptor` held the runs and the class failed as expected), since a passing serialised run proves nothing about the gates |
| W-080 telemetry waits (OpenTelemetry: Npgsql.OpenTelemetry 10 → 11) | Api `ApiTelemetryTests`, Web `WebTelemetryTests` | none |
| W-093 view-count upsert | Api `PostViewCountsTests` | none; same EF-upsert sentence as W-031 |
| W-100 resilience retry rejects 0 (Http.Resilience 11.0.1: PR #124 moved it from 11.0.0; `26d9b0c` already resolves 11.0.1, so the walk runs on it) | Api `SocialClientsTests` | in `SocialHttp.AddSocialClients` (`SocialHttp.cs:79-80`) set `MaxRetryAttempts = 0` and drop the always-false `ShouldHandle`: expected `OptionsValidationException` on the first `CreateClient` (quote it). If 11.0.1 accepts 0 **and** `AFailingAnswer_IsNotRetried_TheScheduleRetries` and `ANetworkError_IsNotRetried` pass, retire W-100 (below). If it accepts 0 but either test fails, keep W-100 and write that in its note |
| W-102 hashtags through a value converter | Api `TagsControllerTests.UpdateTag_HashtagsOnlyChange_ShowsInTheAnonymousCachedRead` | none: kept for 16a's reason (the JSON shape and a migration make it a design change); say so |

Run each row with `dev/with-suite-lock.sh dotnet test tests/<project> --no-build --filter "FullyQualifiedName~<Class>"`.

**If the W-021 probe passes** (either Concurrent* class green with both runners calling
`MigrateAsync` directly): revert the probe and finish the remaining probes. Make **no** item 4
edits; if you have started any, discard them first, staged or not:
`git restore --source=HEAD --staged --worktree docs/workarounds.md AGENTS.md`. Then, if any
remaining probe justifies a W-050 or W-100 retirement, commit it exactly as "Retiring" below says,
including its suite run. Skip only the end-of-brief final run ("Suites"), and stop and report with
the W-021 output and `git status --short` clean. Item 4 is redone once the owner has decided.

**Retiring** (only W-050 and W-100 may be retired in this brief, and only when the probe says so),
per the register: delete the compensating code and both marker lines (for W-100 the retired state
is the probe state, not the default: `MaxRetryAttempts = 0` stays and the always-false
`ShouldHandle` goes; deleting the whole block would bring back the default of 3 retries and fail
both named tests), delete the entry, add a
line under "Retired" (`- W-NNN: <what it was> was retired in brief 21a (EF Core 11.0 GA): <why,
with the test that passes without it>.`); the ID is never reused. Retiring W-050 also replaces, in the
same commit, the "How far to trust" sentence with item 4 step 4's text without its W-050 clause
(so that sentence never names a retired entry, also on the W-021 stop path; the next sentence's
retired W-049 is #142's). Before each retirement commit, run the API, Web and E2E suites
(AGENTS.md: all three once per item; E2E too, because the W-050 query feeds the categories list
the reading pages show) and
`WorkaroundRegisterTests`. One commit per retired entry, before the notes commit, with explicit
paths: W-050 → `src/Croft.Api/Services/CategoryService.cs docs/workarounds.md`; W-100 →
`src/Croft.Api/Social/SocialHttp.cs docs/workarounds.md`. Any other entry
whose probe says "not needed": keep it, write what you saw in its note (on the W-021 stop path,
which writes no notes, put it in the report instead), and list it in the report.

Entries not in the table name no package this brief moves; they are covered by the full suites
passing. Then the header and the two version statements:

1. `docs/workarounds.md:18-23`, the "Written against" sentence, becomes (keep the rest of the
   paragraph; versions other than these are not this brief's to restate, see Out of scope):
   > .NET 11.0.0 (SDK 11.0.100; `sdk` image SDK 11.0.100, `aspnet` image runtime 11.0.0) with the
   > EF Core family on 11.0.0 (EF Core, Relational, Design, Tools, `dotnet-ef`,
   > DataProtection.EntityFrameworkCore and Npgsql.EntityFrameworkCore.PostgreSQL), Npgsql 11.0.0
   > (the driver, through the EF provider), Npgsql.OpenTelemetry 11.0.0,
   > Microsoft.Extensions.Http.Resilience 11.0.1, MudBlazor 9.11.0, Markdig 1.5.0, Playwright
   > 1.64.1, Testcontainers 4.16.0, bUnit 2.12.5, xunit.v3 4.0.2 (the `xunit.v3.mtp-off` package,
   > runner 4.0.1), NUnit 5.0.0 (NUnit3TestAdapter 6.3.1), Microsoft.NET.Test.Sdk 18.12.0,
   > Postgres 18.
2. Same paragraph: after its last sentence, which ends "the rest are covered by the full suites
   passing on GA." (`docs/workarounds.md:31-32`; the sentence wraps across the two lines), append:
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
4. "How far to trust" (`docs/workarounds.md:44-45`): this walk turns more checks from leads into
   observed failures, so replace "Only W-050 was verified (a probe on 2026-10-16 showed the
   DTO-level `Where` does not translate); every other check is a lead, not proof." with:
   > W-050 was verified by a probe on 2026-10-16 (the DTO-level `Where` does not translate), and
   > an entry whose "Re-checked" note says the workaround was removed and a named test then
   > failed is verified by that probe; a probe whose tests still passed proves nothing (W-012,
   > W-025), and every other check is a lead, not proof.

   (Without the W-050 clause it starts "An entry whose …". No brief is named: each note carries
   its own brief label, so the sentence stays true on the W-021 stop path, where 21a writes no
   notes.)

   If W-050 was retired, its retirement commit has already done this step (without the W-050
   clause); skip it. Leave the rest
   of the section as it is (its other drift is follow-up #142).

Tests: the API and Web suites (AGENTS.md: once per item) and Web `WorkaroundRegisterTests`, after
the last edit and before the commit. No E2E (documentation only).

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

Run them yourself, in the foreground. A failing test: `systematic-debugging`, root cause first; a
failure you cannot explain with the packages this brief moves is a stop-and-report, not a
workaround.

## Commit plan

All on `local-124`, explicit paths, `git diff --cached --stat` checked before each commit, no
pushes:
1. item 1: `Croft.Shared.csproj` + lock files;
2. item 3: `MigrationRetry.cs` comment + `MigrationRetryTests.cs`;
3. only if a probe says so: one commit per retired W-050 / W-100;
4. item 4: `docs/workarounds.md` + `AGENTS.md`.

Item 2 has no commit. End with `git status --short` clean apart from files you did not create, and
no probe left in the tree (this holds on the W-021 stop path too).

## Open for the controller (not for the implementer)

- E2E instances: the brief uses the default 1..3; name others in the launch message if another
  brief is running.

## Out of scope

- Any migration; replacing W-102's converter; retiring W-021 or any entry other than W-050/W-100.
- `renovate.json5` (grouping `Npgsql.OpenTelemetry` with the platform packages: follow-up #141).
- PR #122, and every package it moves.
- The other stale versions in "Written against" (the csproj files have MudBlazor 9.12.0, Markdig
  1.6.0, bUnit 2.15.2, xunit.v3 4.0.3; nobody walked the register for those Renovate merges):
  follow-up #142. Not restated here, because restating them would claim a walk that did not happen.
- Pushing, the PR, a release tag, the cluster.

## Amendment history

- **Round 2 (GLM r1 + MiMo r1, 2026-12-04).** Item 3's break-it-once replaced (removing the
  `NpgsqlException` arm cannot fail: the `SocketException` arm still matches); the new test asserts
  the observed outer and inner types and has a stop rule if it is red; doc comment limited to what
  was observed; `Wrapped()` comment may be reworded (no assertion change); `Category=ReadyToRun`
  added to item 3. EF Core 11 rows added, with the dating method (docs history) and the two entries
  new since RC 3; the split-query row is "does not apply" (one RepeatableRead snapshot, GLM's
  evidence; MiMo's "applies" verdict not taken). Superseded owner questions replaced by the
  controller's facts (no removed keywords in production strings, no dashboard on the pool tag;
  follow-ups #141, #142). W-021: probe evidence is the two Concurrent* classes, report which gate
  fired, a pass finishes the walk then stops before item 4's commit. W-022 gains
  `CacheListenerConnectTests`; W-054's note is worded as release-note knowledge and the load
  re-measurement is reported as open; W-060's note cites the W-021 probe; W-100's "accepted but a
  test fails" case is defined; retiring W-050 rewords the "Only W-050 was verified" sentence;
  retirement commits run all three suites. Item 1: `unset CI`, a bounded lock diff, `--locked-mode`
  and `git status` re-run after the suites. Item 4 runs the API and Web suites. Images written as
  `sdk` 11.0.100 / `aspnet` 11.0.0. `test-runner` sentence struck (suites run in the foreground).
  Rejected: MiMo's "the '…passing on GA.' anchor does not exist" (it is at `docs/workarounds.md:31-32`,
  wrapped across two lines; the brief now gives the line numbers).
- **Round 3 (MiMo r2 + GLM r2, 2026-12-04).** Item 1's lock bound replaced by the exact diff,
  measured by regenerating the locks from `5efa815` in a throwaway worktree (32 lines, six files;
  the Microsoft.Extensions.\* packages never appear in a lock file, so the round-2 allowance for
  them was wrong). The break-it-once parenthetical is scoped to the new test (the existing test's
  57P03 case pins the `NpgsqlException` arm) and names both arms. The two EF rows say "added to
  the page after RC 3" with behaviour dated by its efcore PR, plus the RC 3 publish dates; review
  residue removed. A W-021 pass now has a defined end state. W-100's retired state is the probe
  state. The API's W-021 gate is named `RendezvousCommandInterceptor` (not a W-060 site). The stale
  "if the lock files resolve a different Npgsql" sentence is gone. The logged exception type
  becomes a second operator-visible change, widening the rolling-deploy sentence, with an alert-rule
  question for the controller. The outer type is reported if it is not `NpgsqlException`. Line
  references corrected (`MigrationRetry.cs:42-48`, `MigrationRetryTests.cs:24`). Not taken: MiMo's
  rewording of the rest of "How far to trust" (`workarounds.md:44`, "every other check is a lead"):
  register-header drift, follow-up #142.
- **Round 4 (GLM r3 + MiMo r3, 2026-12-04).** Round 3's premise was wrong: EFCore.PG dropped the
  transient wrapper and added the 40001/40P01 mapping in PR #3981, in `11.0.0-rc.2` (checked:
  `NpgsqlExecutionStrategy.cs` is at tag `v10.0.0`, absent at `v11.0.0-rc.2`, `-rc.3`, `v11.0.0`),
  so production on v0.7.18 (EFCore.PG RC 3, Npgsql 10.0.3) already has it. The logged-type change
  is history, the row applies to the comment only, the rolling-deploy sentence names v0.7.18 and
  has one difference (the pool tag), the alert question is gone, and the comment instructions say
  "EF Core 10 / EFCore.PG 10 shape". The W-021 stop path discards item 4 edits first
  (`git restore --source=HEAD --staged --worktree`), commits a retirement only if one is justified
  and with its suites, and skips only the final run. The lock diff gives `--stat` as git prints it
  (14 / 10 per file, 32 insertions and 32 deletions in six files) and
  both hashes in full. The API gate is described by observation, not classified against W-060;
  round 3's "missing W-060 marker" remark is withdrawn (the gate keys on the `DbContext`, not
  command text). Retirement commits name their paths. "Bounded diff" residue removed. The W-050
  probe keeps `ThenBy`/`Take`. The W-100 row says the base already resolves 11.0.1. Round 3's
  rejection of MiMo 6a is reversed: item 4 step 4 rewrites the one "How far to trust" sentence this
  walk falsifies; the rest of that section stays with #142.
- **Round 5 (GLM r4 + MiMo r4, 2026-12-05).** `origin/main` moved to `9ddaae2` (v0.8.0, brief 20a);
  `local-124` merged it as `26d9b0c` (no rebase). It touches no csproj, lock file or EF model; the
  lock diff, re-run from `26d9b0c`, is identical, and both contexts still report no model changes;
  the cited `docs/workarounds.md` lines (18-23, 31-32, 44-45) did not move (W-044's removal is at
  394). The "How far to trust" replacement no longer over-claims: only a probe whose named test
  failed verifies (W-012 and W-025 passed their probes), and it names no brief. The retirement
  claim is scoped to that sentence (W-049 stays #142's). The no-alert-rules fact is recorded. The
  stop path routes kept-entry observations to the report. `git diff HEAD --stat` replaces
  `git diff --stat`, described as its number column. The 40001/40P01 row carries the PR #3981
  pointer. The opaque "categories list" fragment is explained. Round 4's note on GLM's "64" is
  corrected: 64 is the sum of the per-file counts, the same diff as 32 insertions plus 32
  deletions. Checked, no change: the `croft.shared` tail is one changed line per file (5 per
  downstream file, re-measured). Left to the owner: `MigrationRetryTests.cs:115`'s because-text
  "production's wrapper" (part of an existing assertion; rule 5).
