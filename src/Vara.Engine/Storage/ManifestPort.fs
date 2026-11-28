namespace Vara.Engine

open System
open Vara.Domain

/// Raised when a manifest was written by a newer build than this one: opening it could misread or damage it, so no
/// command touches it. The CLI reports it as a hard error.
type ManifestSchemaTooNew(found: int, supported: int) =
    inherit
        Exception
            ($"The backup state of this profile is schema version {found}, " +
             $"but this version of vara supports up to version {supported}. Use a newer vara with it.")

    member _.Found: int = found
    member _.Supported: int = supported

/// The open write session of a run. The durability contract of the manifest is stated on its members: a run relies on
/// it for crash safety, so every implementation must keep it.
type ManifestBatch =
    {
        /// Buffers one row. It is not durable until a checkpoint (or the final commit) returns.
        Record: int64 -> ManifestRow -> unit
        /// Writes how the snapshot ended, with its totals, in the same unit of work as the rows: they become durable
        /// together at the next checkpoint.
        FinishSnapshot: int64 -> SnapshotStatus -> DateTimeOffset -> Counts -> unit
        /// Makes everything buffered so far durable at once and returns the batch that continues it. The batch it was
        /// called on must not be used again.
        Checkpoint: unit -> ManifestBatch
        /// Drops what was buffered since the last checkpoint and ends the batch. Earlier checkpoints stay durable.
        Discard: unit -> unit
    }

/// An open manifest. One type serves read-only and read-write opens: a read-only handle raises on write, and so does
/// one on a target that has no manifest, which reads as empty. Reads that return a sequence are lazy and valid only
/// while the handle is open.
type ManifestHandle =
    {
        /// Every row, oldest first.
        AllVersions: unit -> FileVersion seq
        /// The rows recorded for one path (letter case ignored), newest first.
        VersionsOfPath: MirrorPath -> FileVersion list
        /// The rows one snapshot recorded.
        SnapshotVersions: int64 -> FileVersion seq
        /// Whether any row is recorded for the path.
        HasPath: string -> bool
        /// Whether any row is recorded under the directory prefix (which ends in a separator).
        HasPrefix: string -> bool
        /// Every snapshot, newest first.
        Snapshots: unit -> SnapshotInfo list
        /// Every content hash that some row references.
        ReferencedHashes: unit -> Set<ContentHash>
        /// Each referenced content hash with the largest size recorded for it, by hash.
        ReferencedSizes: unit -> (ContentHash * int64) list
        /// The distinct paths that some row records with this content, by path.
        PathsForHash: ContentHash -> string list
        /// Removes the listed snapshots, except rows that are the current state of their path, and returns how many
        /// went. The removal is durable, power loss included, when it returns.
        RemoveSnapshots: int64 list -> int
        /// Marks every snapshot still `Running` as failed: the run that began it died.
        ReconcileIncompleteSnapshots: DateTimeOffset -> unit
        /// Starts a snapshot and makes it durable at once, outside any batch, so that an interrupted run stays
        /// discoverable as `Running`.
        BeginSnapshot: DateTimeOffset -> int64
        /// Opens the run's write session.
        BeginBatch: unit -> ManifestBatch
        /// The latest non-deleted state of every tracked path.
        CurrentState: unit -> TrackedPaths
        /// Releases the manifest.
        Close: unit -> unit
    }

/// Opens the manifest of the target rooted at a directory. No storage location crosses it. A manifest newer than this
/// build supports is refused with `ManifestSchemaTooNew`.
type ManifestFactory =
    {
        /// Whether the target has a manifest.
        Exists: string -> bool
        /// Opens for reading only and never creates anything; a target without a manifest reads as empty.
        OpenReadOnly: string -> ManifestHandle
        /// Opens for writing; with `createIfMissing` false, a target without a manifest opens as empty.
        OpenReadWrite: string -> bool -> ManifestHandle
    }

/// The read-only queries of the history commands, over an open manifest. Each returns rows (or a reduction a
/// database does better than the domain) and decides nothing.
module ManifestQueries =
    let allVersions (handle: ManifestHandle) : FileVersion seq = handle.AllVersions()

    let versionsOfPath (handle: ManifestHandle) (path: MirrorPath) : FileVersion list = handle.VersionsOfPath path

    let snapshotVersions (handle: ManifestHandle) (snapshotId: int64) : FileVersion seq =
        handle.SnapshotVersions snapshotId

    let hasPath (handle: ManifestHandle) (path: string) : bool = handle.HasPath path

    let hasPrefix (handle: ManifestHandle) (prefix: string) : bool = handle.HasPrefix prefix

    let snapshots (handle: ManifestHandle) : SnapshotInfo list = handle.Snapshots()

/// What prune and check need of the manifest: queries that decide nothing, and the one writer, besides a backup run,
/// that changes it.
module ManifestMaintenance =
    let referencedHashes (handle: ManifestHandle) : Set<ContentHash> = handle.ReferencedHashes()

    let referencedSizes (handle: ManifestHandle) : (ContentHash * int64) list = handle.ReferencedSizes()

    let pathsForHash (handle: ManifestHandle) (hash: ContentHash) : string list = handle.PathsForHash hash

    let removeSnapshots (handle: ManifestHandle) (snapshotIds: int64 list) : int = handle.RemoveSnapshots snapshotIds
