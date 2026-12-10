module Furst.Tests.CompileHelper

open System.IO

let private compileIn (tmpDir: string) (options: Compiler.CompileOptions) (files: (string * string) list) =
    let srcDir = Path.Combine(tmpDir, "src")
    Directory.CreateDirectory(srcDir) |> ignore
    let paths =
        files |> List.map (fun (name, source) ->
            let path = Path.Combine(srcDir, name)
            File.WriteAllText(path, source)
            path)
    let result = Compiler.compileFiles options paths
    try Directory.Delete(tmpDir, true) with _ -> ()
    result

let private newTempDir () = Path.Combine(Path.GetTempPath(), System.Guid.NewGuid().ToString())

let compileSource (files: (string * string) list) = compileIn (newTempDir ()) Compiler.defaultOptions files

let compileUnsafeSource (files: (string * string) list) =
    compileIn (newTempDir ()) { Compiler.defaultOptions with AllowUnsafe = true } files

let compileSourceAsLibrary (libRoot: string) (files: (string * string) list) =
    compileIn (newTempDir ()) { Compiler.defaultOptions with LibRoot = Some libRoot } files

let compileWithManifest (manifestLines: string array) (files: (string * string) list) =
    let tmpDir = newTempDir ()
    Directory.CreateDirectory(tmpDir) |> ignore
    let manifestPath = Path.Combine(tmpDir, "libdep.fsi")
    File.WriteAllLines(manifestPath, manifestLines)
    compileIn tmpDir { Compiler.defaultOptions with Manifests = [ manifestPath ] } files
