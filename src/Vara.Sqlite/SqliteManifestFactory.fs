namespace Vara.Sqlite

open System.IO
open Vara.Engine

/// The SQLite implementation of the engine's manifest port. It is the only public surface of this project.
module SqliteManifestFactory =
    /// Where the manifest of the target rooted at `targetRoot` lives. Every caller asks here, so the layout is stated
    /// once.
    let pathIn (targetRoot: string) : string =
        SqliteManifest.pathIn targetRoot

    let rec private batchOf (batch: SqliteBatch) : ManifestBatch =
        { Record = SqliteManifest.record batch
          FinishSnapshot = SqliteManifest.finishSnapshot batch
          Checkpoint = fun () -> batchOf (SqliteManifest.checkpoint batch)
          Discard = fun () -> SqliteManifest.discard batch }

    let private handleOf (handle: SqliteHandle) : ManifestHandle =
        { AllVersions = fun () -> SqliteQueries.allVersions handle
          VersionsOfPath = SqliteQueries.versionsOfPath handle
          SnapshotVersions = SqliteQueries.snapshotVersions handle
          HasPath = SqliteQueries.hasPath handle
          HasPrefix = SqliteQueries.hasPrefix handle
          Snapshots = fun () -> SqliteQueries.snapshots handle
          ReferencedHashes = fun () -> SqliteMaintenance.referencedHashes handle
          ReferencedSizes = fun () -> SqliteMaintenance.referencedSizes handle
          PathsForHash = SqliteMaintenance.pathsForHash handle
          RemoveSnapshots = SqliteMaintenance.removeSnapshots handle
          ReconcileIncompleteSnapshots = SqliteManifest.reconcileIncompleteSnapshots handle
          BeginSnapshot = SqliteManifest.beginSnapshot handle
          BeginBatch = fun () -> batchOf (SqliteManifest.beginBatch handle)
          CurrentState = fun () -> SqliteManifest.currentState handle
          Close = fun () -> SqliteManifest.close handle }

    /// The factory that opens `.vara/profile.db` under a target root.
    let create: ManifestFactory =
        { Exists = fun targetRoot -> File.Exists(pathIn targetRoot)
          OpenReadOnly = fun targetRoot -> handleOf (SqliteManifest.openReadOnly (pathIn targetRoot))
          OpenReadWrite =
            fun targetRoot createIfMissing -> handleOf (SqliteManifest.openAt (pathIn targetRoot) createIfMissing) }
