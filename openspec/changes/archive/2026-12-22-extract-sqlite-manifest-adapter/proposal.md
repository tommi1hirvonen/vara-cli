## Why

`Vara.Engine` mixes backup orchestration with the SQLite manifest implementation. `ManifestHandle` and `ManifestBatch` expose `SqliteConnection`/`SqliteTransaction`, so ADO.NET types leak through the engine into every CLI history, prune and check command, and the engine owns the SQLite packages. This couples orchestration to one storage technology, blocks testing the runs in isolation from the store, and makes a later change of SQL technology invasive. The engine only depends on a durability contract (immediate snapshot start, buffered rows, atomic checkpoint, rollback to the last checkpoint); that contract can be a port with SQLite as one adapter.

## What Changes

- Introduce a manifest port in `Vara.Engine`: records of functions (matching the existing `BackupEnv`/`ExecutionEnv` idiom) for the write session, the read/query side, maintenance, and a factory that opens a manifest and names its location. The port uses only Domain types (`ManifestRow`, `FileVersion`, `SnapshotInfo`, `TrackedPaths`, `ContentHash`).
- Move `SqliteManifest`, `ManifestSql`, `ManifestSchema`, `ManifestQueries`, `ManifestMaintenance`, `CommandBuilder` and the SQLite package references into a new project `src/Vara.Sqlite`, which references `Vara.Engine`.
- `ManifestSchemaTooNew` stays in the engine, as the port's refusal type.
- Runs (`BackupRun`, `PruneRun`, `CheckRun`, `Execution`), `ProfileResolution` and the CLI commands consume the port instead of SQLite modules.
- `Vara.Cli` composes the SQLite implementation and passes it to the engine.
- Tests: manifest tests move to a new `tests/Vara.Sqlite.Tests` together with a port contract suite covering the durability semantics; engine, CLI and benchmark projects reference `Vara.Sqlite` and use real SQLite.
- Performance gate: capture a benchmark baseline before the refactor and compare after it; a noticeable regression means the design is re-evaluated.
- No change to behavior, the on-disk `profile.db` format, or the schema version.

Non-goals: moving `ContentStore`, `Kernel32` or `Hashing` out of the engine; adding a second backend; an in-memory fake store; moving winner-resolution logic out of the adapter.

## Capabilities

### New Capabilities
<!-- None: no spec-level behavior changes. -->

### Modified Capabilities
<!-- None: existing requirements (crash safety, checkpointing, manifest versioning) must hold unchanged. -->

## Impact

- Code: `src/Vara.Engine` (Storage, Runs, Config/ProfileResolution), `src/Vara.Cli` (commands, composition), new `src/Vara.Sqlite`, `Vara.slnx`.
- Dependencies: `Microsoft.Data.Sqlite.Core` and `SQLitePCLRaw.bundle_winsqlite3` move from `Vara.Engine` to `Vara.Sqlite`; `InternalsVisibleTo` entries are adjusted.
- Tests and benchmarks: `Vara.Engine.Tests`, `Vara.Cli.Tests`, `Vara.Benchmarks` gain a `Vara.Sqlite` reference; new `Vara.Sqlite.Tests` project.
