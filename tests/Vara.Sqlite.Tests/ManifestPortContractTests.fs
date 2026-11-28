/// The durability contract of the engine's manifest port (`ManifestFactory`, `ManifestHandle`, `ManifestBatch`),
/// asserted against the SQLite adapter. The checks speak the port only, so another backend can run them by supplying
/// its factory and a way to make a manifest newer than the build supports.
module Vara.Sqlite.Tests.ManifestPortContractTests

open System
open System.IO
open Microsoft.Data.Sqlite
open Xunit
open Vara.Domain
open Vara.Engine
open Vara.Sqlite
open Vara.Sqlite.Tests

let private factory: ManifestFactory = SqliteManifestFactory.create

let private at (minutes: int) = DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(float minutes)

let private row (path: string) : ManifestRow =
    { RowPath = MirrorPath.ofString path
      PreviousPath = ValueNone
      Content =
        RowContent.Regular
            { Hash = (ContentHash.tryCreate "aa11").Value
              Size = 1L
              SourceModifiedAt = at 0
              Quick = ValueNone }
      Kind = ChangeKind.Added
      RecordedAt = at 1 }

/// Runs the body on a freshly opened handle and closes it.
let private withHandle (root: string) (body: ManifestHandle -> 'a) : 'a =
    let handle = factory.OpenReadWrite root true

    try
        body handle
    finally
        handle.Close()

let private pathsIn (root: string) : string list =
    let handle = factory.OpenReadOnly root

    try
        handle.AllVersions() |> Seq.map (fun version -> MirrorPath.value version.Row.RowPath) |> List.ofSeq
    finally
        handle.Close()

let private statusesIn (root: string) : SnapshotStatus list =
    let handle = factory.OpenReadOnly root

    try
        handle.Snapshots() |> List.map _.Status
    finally
        handle.Close()

module ``The manifest port keeps its durability contract`` =
    [<Fact>]
    let ``A snapshot start is durable outside the batch`` () =
        TempDir.using (fun root ->
            withHandle root (fun handle ->
                handle.BeginSnapshot(at 0) |> ignore
                handle.BeginBatch().Discard())

            Assert.Equal<SnapshotStatus list>([ SnapshotStatus.Running ], statusesIn root))

    [<Fact>]
    let ``Discarding drops only the rows since the last checkpoint`` () =
        TempDir.using (fun root ->
            withHandle root (fun handle ->
                let snapshot = handle.BeginSnapshot(at 0)
                let batch = handle.BeginBatch()
                batch.Record snapshot (row "C\\kept")
                let next = batch.Checkpoint()
                next.Record snapshot (row "C\\lost")
                next.Discard())

            Assert.Equal<string list>([ "C\\kept" ], pathsIn root))

    [<Fact>]
    let ``Checkpointed rows survive closing without a final commit`` () =
        TempDir.using (fun root ->
            withHandle root (fun handle ->
                let snapshot = handle.BeginSnapshot(at 0)
                let batch = handle.BeginBatch()
                batch.Record snapshot (row "C\\kept")
                let next = batch.Checkpoint()
                next.Record snapshot (row "C\\lost"))
            // Closed with the second batch still open.

            Assert.Equal<string list>([ "C\\kept" ], pathsIn root))

    [<Fact>]
    let ``Recording a failure commits it`` () =
        TempDir.using (fun root ->
            withHandle root (fun handle ->
                let snapshot = handle.BeginSnapshot(at 0)
                let batch = handle.BeginBatch()
                batch.FinishSnapshot snapshot SnapshotStatus.Failed (at 2) (Run.initial (at 0)).Counts
                batch.Checkpoint().Discard())

            Assert.Equal<SnapshotStatus list>([ SnapshotStatus.Failed ], statusesIn root))

    [<Fact>]
    let ``A read-only open of a missing manifest reads as empty and writes nothing`` () =
        TempDir.using (fun root ->
            Assert.False(factory.Exists root)
            let handle = factory.OpenReadOnly root

            try
                Assert.Empty(handle.AllVersions())
                Assert.Empty(handle.Snapshots())
                Assert.Empty(handle.CurrentState())
                Assert.Throws<InvalidOperationException>(fun () -> handle.BeginSnapshot(at 0) |> ignore) |> ignore
            finally
                handle.Close()

            Assert.False(factory.Exists root)
            Assert.False(Directory.Exists(Path.Combine(root, ".vara"))))

    [<Fact>]
    let ``A manifest newer than the build supports is refused`` () =
        TempDir.using (fun root ->
            withHandle root ignore
            Assert.True(factory.Exists root)

            use connection = new SqliteConnection $"Data Source={SqliteManifestFactory.pathIn root};Pooling=False"
            connection.Open()
            use command = connection.CreateCommand()
            command.CommandText <- $"PRAGMA user_version = {ManifestSchema.currentVersion + 1};"
            command.ExecuteNonQuery() |> ignore
            connection.Close()

            Assert.Throws<ManifestSchemaTooNew>(fun () -> factory.OpenReadOnly root |> ignore) |> ignore
            Assert.Throws<ManifestSchemaTooNew>(fun () -> factory.OpenReadWrite root true |> ignore) |> ignore)
