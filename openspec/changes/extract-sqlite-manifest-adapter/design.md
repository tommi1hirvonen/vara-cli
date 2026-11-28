## Context

See proposal.md for motivation. Current state:

- `ManifestHandle = { Connection: SqliteConnection voption }` and `ManifestBatch = { BatchConnection; Transaction }` are public and flow through `BackupRun`, `Execution`, `PruneRun`, `CheckRun` and the CLI commands (`HistorySession.withManifest`, `ChangeTree`, `RestoreCommand`).
- The engine relies on a durability contract, not on SQL: the snapshot row is committed at once (so an interrupted run stays `Running`); rows are buffered in a batch; a checkpoint atomically commits and opens a fresh batch; discard rolls back only what was written since the last checkpoint; the final outcome commits together with the last rows (`BackupRun.recordFailure`, `Execution` recorder).
- A read-only handle on a target with no `profile.db` reads as empty and raises on write.
- The engine already injects effects as records of functions (`BackupEnv`: `Clock`, `OpenRead`, `Diagnostics`, ...). Domain already owns `ManifestRow`, `RowContent`, `FileContent`, `TrackedPaths`, `FileVersion`, `SnapshotInfo`.
- The engine retains other infrastructure (`ContentStore`, `Kernel32`, `Hashing`); this change does not make it free of I/O.

## Goals / Non-Goals

**Goals:**
- No SQLite type or package in `Vara.Engine` or `Vara.Cli` signatures, apart from the composition root.
- The port states the durability contract in its documentation and is verified by one contract suite.
- No measurable performance regression on backup and tree-browsing paths.

**Non-Goals:**
- A second backend, an in-memory fake, or schema/format changes.
- Reworking batch threading in `Execution` beyond what the new types force.

## Decisions

**D1. Port as records of functions in `Vara.Engine`, not .NET interfaces.** Matches the existing env-record idiom and keeps call sites as plain function application. Alternative: F# interfaces/object expressions; rejected as inconsistent with the codebase, with no benefit here.

**D2. One handle, one batch, one factory.** All in `Vara.Engine`, speaking Domain types only; the operations mirror today's `SqliteManifest`, `ManifestQueries` and `ManifestMaintenance` surface one to one.
- `ManifestHandle` (keeps its name, so signatures in `ChangeTree`, `RestoreCommand`, `PruneRun`, `CheckRun` do not change): a record of closures with the reads (`AllVersions`, `VersionsOfPath`, `SnapshotVersions`, `HasPath`, `HasPrefix`, `Snapshots`), maintenance (`ReferencedHashes`, `ReferencedSizes`, `PathsForHash`, `RemoveSnapshots`), run writes (`ReconcileIncompleteSnapshots`, `BeginSnapshot`, `BeginBatch`, `CurrentState`) and `Close`. One type serves read-only and read-write opens, as today: a read-only handle (or one on a target without a manifest) raises on write, and the latter reads as empty.
- `ManifestBatch` (port type): a record of closures `Record`, `FinishSnapshot`, `Checkpoint` (returns the next batch) and `Discard`.
- `ManifestFactory`: root-based, `Exists targetRoot`, `OpenReadOnly targetRoot`, `OpenReadWrite targetRoot createIfMissing`.
- The Engine keeps thin `ManifestQueries` and `ManifestMaintenance` modules with the current function names, delegating to the handle, so the roughly 25 call sites in runs and CLI commands stay textually the same. Adapter modules in `Vara.Sqlite` are internal and renamed to avoid clashing with them.

**D3. Batch is an opaque, stateful handle with closure operations; `Checkpoint` returns the next batch.** This keeps today's `Execution` threading (`Batch = checkpoint batch`) and the `ended.Batch` usage in `BackupRun` almost unchanged, so the semantics of "which batch is open" stay explicit. Alternative: mutable batch with `Checkpoint: unit -> unit`; simpler but changes the recorder's value-threaded structure and risks losing track of the latest batch on failure.

**D4. The port is keyed by target root; no database path crosses it.** `SqliteManifest.pathIn` (`.vara\profile.db`) stays in the adapter, public for tests that inspect the file. `ProfileResolution.findTargetRoot` already takes `manifestExists`; `fromDirectory` and `forBrowsing` gain that parameter instead of calling `pathIn` and `File.Exists`, fed by `factory.Exists`. Alternative: a `PathIn` function on the factory; rejected because it leaks a file path that a different backend might not have.

**D5. `ManifestSchemaTooNew` stays in the engine** so the CLI keeps matching it without referencing `Vara.Sqlite`; the adapter raises it.

**D6. Composition and wiring.** `Vara.Cli`'s composition root builds the factory from `Vara.Sqlite` and supplies it through a new `CliEnv.Manifests` field. `BackupEnv` and `PruneEnv` get a `Manifests` field, so `BackupRun.live` and `PruneRun.live` take the factory as a parameter (about 20 call sites, mostly tests); `CheckRun.execute` keeps taking a handle, which `CheckCommand` opens through `env.Manifests`. `HistorySession.withManifest` gains an `env` parameter (its few command call sites have one in scope). `Vara.Sqlite` references only `Vara.Engine` (and transitively Domain); `Vara.Cli` references both. `Vara.Sqlite` sets `IsAotCompatible`, like Engine, because `vara.exe` is published with Native AOT.

**D7. Real SQLite in Engine, CLI and benchmark tests; no fake.** A fake cannot prove atomic commit or rollback, which are reliability-critical. Test projects are composition roots, so referencing `Vara.Sqlite` is not a layering violation.

**D8. A port contract suite in `tests/Vara.Sqlite.Tests`** (xUnit) asserts: snapshot start is durable outside the batch; discard drops only rows since the last checkpoint; checkpointed rows survive closing without a final commit; failure recording commits; read-only on a missing database reads empty and write raises; a newer schema is refused. Existing `SqliteManifestTests` and `ManifestVersioningTests` move there. The suite is written against the port so a future backend can run it.

**D9. Performance guard.** Hot paths are `Record` (per row), the streaming reads (`AllVersions`, `SnapshotVersions`) and `CurrentState`. They stay a single closure call with no extra allocation, no async wrapper and no materialization at the boundary; reads remain lazy `seq` valid while the handle is open. Baseline `BackupTransferBenchmarks` and `TreeBrowserBenchmarks` (plus fixtures) before the refactor; compare after. A noticeable regression reopens this design.

**D10. Winner-resolution (`ManifestSql.resolve`) stays in the adapter.** Moving that logic into Domain is a separate refactor.

## Risks / Trade-offs

- [Subtle change of transaction/checkpoint semantics] → Contract suite plus the existing crash/checkpoint engine tests run against real SQLite; behavior and file format must be byte-for-byte compatible with existing manifests.
- [Performance regression from indirection] → D9 baseline and comparison gate.
- [Handle lifetime errors, e.g. lazy `seq` outliving a closed connection] → Keep the existing `withManifest`/close-after-use pattern; contract tests enumerate before close and assert the documented lifetime.
- [Port too SQL-shaped to suit another backend] → Operations are domain-level, mirroring today's surface; only validated against one backend, accepted.
- [Large mechanical diff across engine, CLI, tests] → Staged tasks, building and testing after each stage.
- [`InternalsVisibleTo`/`CommandBuilder` visibility after the move] → `CommandBuilder` and `ManifestSql` become internal to `Vara.Sqlite`; `Vara.Sqlite.Tests` gets access via `InternalsVisibleTo`; the Engine's own `InternalsVisibleTo` stays for the remaining engine tests.
- [Native AOT and SQLite initialization: no explicit `SQLitePCL` init exists, so the `winsqlite3` bundle must still be loaded and initialized once it is referenced from `Vara.Sqlite` instead of Engine] → `PortableDistributionTests` (publish, run a backup against the OS `winsqlite3.dll`) is the gate and runs right after the move.
- [`SpecCoverageTests` finds spec scenarios by reflecting over `Vara.Domain.Tests`, `Vara.Engine.Tests` and `Vara.Cli.Tests`; scenario-named manifest tests moved to `Vara.Sqlite.Tests` would show as uncovered] → add `Vara.Sqlite.Tests` to its assembly list and project references.
- [Test projects use `SqliteConnection` directly to inspect or alter the database (about a dozen sites, plus `ClearAllPools`)] → they reference `Vara.Sqlite`, which brings `Microsoft.Data.Sqlite.Core` transitively; no change to those tests beyond references.

## Migration Plan

1. Baseline benchmarks.
2. Add ports and wire engine/CLI to them while the adapter is still in the engine project (builds and tests stay green).
3. Create `Vara.Sqlite`, move the adapter and packages, adjust references and `Vara.slnx`; run the portable-distribution (Native AOT) tests immediately.
4. Move and add tests (including the spec-coverage assembly list); update benchmarks.
5. Compare benchmarks; run full test suite, including portable-distribution tests.

Rollback is reverting the change; there is no data migration.

## Feasibility notes

Checked against the code (no prototype written):
- The adapter depends only on Domain types (`Counts`, `ChangeKind`, `SnapshotStatus`, `ManifestRow`, ...) and `ManifestSchemaTooNew`; it uses nothing from `ContentStore`, `Flow`, `FileSupport` or `Hashing`, so it moves out cleanly.
- The `.vara` directory is shared with `ContentStore` and `RunLock`, but only `SqliteManifest.pathIn` references `profile.db`.
- Nothing outside the manifest modules touches `SqliteConnection` in `src`; every use is behind `ManifestHandle`/`ManifestBatch`.
- The solution builds clean today (Release, 0 warnings), so the baseline is known good.
- Batch threading survives as is: `Recorder` (struct) holds the batch and `Checkpoint` returns the next one.

## Open Questions

None.
