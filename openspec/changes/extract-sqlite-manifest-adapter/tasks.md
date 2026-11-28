## 1. Baseline

- [ ] 1.1 Run `Vara.Benchmarks` (`BackupTransferBenchmarks`, `TreeBrowserBenchmarks`) on the unmodified code and save the results outside the repo as the baseline; verify results exist for every benchmark
- [ ] 1.2 Run the full test suite and verify it is green before any change

## 2. Define the ports in Vara.Engine

- [ ] 2.1 Add the port types (`ManifestHandle`, `ManifestBatch`, `ManifestFactory`) with the durability contract documented on them, plus thin `ManifestQueries`/`ManifestMaintenance` delegating modules; verify `Vara.Engine` builds
- [ ] 2.2 Implement the factory over the existing SQLite modules (still inside `Vara.Engine`, root-based `Exists`/`OpenReadOnly`/`OpenReadWrite`) and verify it builds, with `ManifestSchemaTooNew` unchanged

## 3. Move consumers onto the port

- [ ] 3.1 Convert `Execution` and `BackupRun` to the port (`Manifests` field on `BackupEnv`, `BackupRun.live` takes the factory) and verify the engine builds with no direct `SqliteManifest` use in those files
- [ ] 3.2 Replace `pathIn`/`File.Exists` in `ProfileResolution.fromDirectory` and `forBrowsing` with an injected `manifestExists` taking the target root; update the four `ConfigurationTests` call sites and verify they pass
- [ ] 3.3 Convert `PruneRun` (`Manifests` on `PruneEnv`, `PruneRun.live` takes the factory) and `CheckRun`, and verify the engine builds
- [ ] 3.4 Add `CliEnv.Manifests`; convert the CLI commands, `HistorySession.withManifest` (now takes `env`), `ChangeTree` and `RestoreCommand` to the port, and verify `Vara.Cli` builds with no `SqliteManifest` references outside the composition root
- [ ] 3.5 Adapt existing tests and benchmarks to the new signatures and verify the full test suite is still green

## 4. Extract Vara.Sqlite

- [ ] 4.1 Create `src/Vara.Sqlite` (`IsAotCompatible`, references `Vara.Engine`), add it to `Vara.slnx`, move `SqliteManifest`, `ManifestSql`, `ManifestSchema`, the query and maintenance implementations (renamed, internal) and `CommandBuilder`, and move the SQLite package references out of `Vara.Engine`; verify the solution builds and `Vara.Engine.fsproj` has no SQLite packages
- [ ] 4.2 Expose a single public factory from `Vara.Sqlite` (plus `pathIn` for tests), keep everything else internal, and add `InternalsVisibleTo` for the new test project; verify the build
- [ ] 4.3 Compose the SQLite factory in `Vara.Cli` (`CliEnv.live`, `MakeBackupEnv`, `Program`) and verify the CLI runs a backup, `snapshots`, `history`, `prune` and `check` against a temp profile
- [ ] 4.4 Run `PortableDistributionTests` (Native AOT publish, OS `winsqlite3.dll`, no companion native library) and verify they pass, which shows the SQLite bundle still initializes from `Vara.Sqlite`

## 5. Tests

- [ ] 5.1 Create `tests/Vara.Sqlite.Tests` (xUnit) and move `SqliteManifestTests` and `ManifestVersioningTests` into it; verify they pass
- [ ] 5.2 Add the port contract suite from design D8 (durable snapshot start, discard-to-last-checkpoint, checkpoint survival without final commit, failure recording, read-only on missing database, newer-schema refusal) and verify it passes
- [ ] 5.3 Point `Vara.Engine.Tests`, `Vara.Cli.Tests` and `Vara.Benchmarks` at `Vara.Sqlite`; add `Vara.Sqlite.Tests` to `Vara.Engine.Tests`' project references and to `SpecCoverageTests.testAssemblies`; verify the full test suite, including spec coverage, is green

## 6. Performance and wrap-up

- [ ] 6.1 Re-run the benchmarks from 1.1 and compare with the baseline; verify there is no noticeable regression, otherwise stop and report for design re-evaluation
- [ ] 6.2 Confirm no SQLite type or namespace appears in `Vara.Engine` or in `Vara.Cli` outside the composition root, and run `openspec validate extract-sqlite-manifest-adapter`
