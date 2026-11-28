/// A scratch directory per test, removed afterwards.
module Vara.Sqlite.Tests.TempDir

open System
open System.IO

/// Runs the body with a fresh empty directory, and removes it afterwards even when the body fails.
let using (body: string -> 'T) : 'T =
    let root = Path.Combine(Path.GetTempPath(), $"vara-sqlite-test-{Guid.NewGuid():N}")
    Directory.CreateDirectory root |> ignore

    try
        body root
    finally
        // A connection left pooled keeps the database file open.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools()

        if Directory.Exists root then
            for file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories) |> Seq.toArray do
                File.SetAttributes(file, FileAttributes.Normal)

            Directory.Delete(root, true)
