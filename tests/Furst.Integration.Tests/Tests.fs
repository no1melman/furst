module Furst.Integration.TestHelper

open System
open System.IO
open System.Diagnostics

let private projectRoot =
    let mutable dir = DirectoryInfo(__SOURCE_DIRECTORY__)
    while dir <> null && not (File.Exists(Path.Combine(dir.FullName, "flake.nix"))) do
        dir <- dir.Parent
    dir.FullName

let private furstBin = Path.Combine(projectRoot, "build", "furst")

type RunResult = {
    ExitCode: int
    Stdout: string
    Stderr: string
}

let runTool (exe: string) (args: string list) (workDir: string) =
    let psi = ProcessStartInfo(exe)
    for arg in args do psi.ArgumentList.Add arg
    psi.WorkingDirectory <- workDir
    psi.RedirectStandardOutput <- true
    psi.RedirectStandardError <- true
    psi.UseShellExecute <- false
    let proc = Process.Start(psi)
    let stdout = proc.StandardOutput.ReadToEnd()
    let stderr = proc.StandardError.ReadToEnd()
    proc.WaitForExit()
    { ExitCode = proc.ExitCode; Stdout = stdout; Stderr = stderr }

/// Scaffold a temporary Furst project, build it, and optionally run it.
/// Returns (buildResult, runResult option).
type ProjectFixture = {
    Dir: string
    Name: string
}

let private newTempDir (prefix: string) =
    let dir = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString())
    Directory.CreateDirectory(dir) |> ignore
    dir

/// Write furst.yaml (`header` holds the type, library and dependency keys) and sources into `dir`.
let createProjectAt (dir: string) (name: string) (header: string) (sources: (string * string) list) =
    let srcDir = Path.Combine(dir, "src")
    Directory.CreateDirectory(srcDir) |> ignore

    let sourceEntries =
        sources
        |> List.map (fun (fileName, _) -> $"  - src/{fileName}")
        |> String.concat "\n"

    let yaml = $"""name: {name}
version: 0.1.0
{header}
sources:
{sourceEntries}
targets:
  - arch: x86_64
    os: linux
"""
    File.WriteAllText(Path.Combine(dir, "furst.yaml"), yaml)

    for (fileName, content) in sources do
        File.WriteAllText(Path.Combine(srcDir, fileName), content)

    { Dir = dir; Name = name }

let createProject (name: string) (projectType: string) (sources: (string * string) list) =
    createProjectAt (newTempDir "") name $"type: {projectType}" sources

let createLibraryProject (name: string) (libName: string) (sources: (string * string) list) =
    createProjectAt (newTempDir "") name $"type: library\nlibrary:\n  name: {libName}" sources

/// A fresh temp directory whose path contains spaces.
let createSpacedTempDir () = newTempDir "furst spaced "

let buildProject (fixture: ProjectFixture) =
    // Put furst on PATH
    let env = Environment.GetEnvironmentVariable("PATH")
    let buildDir = Path.GetDirectoryName(furstBin)
    Environment.SetEnvironmentVariable("PATH", $"{buildDir}:{env}")
    let result = runTool furstBin [ "build" ] fixture.Dir
    Environment.SetEnvironmentVariable("PATH", env)
    result

let runProject (fixture: ProjectFixture) =
    let env = Environment.GetEnvironmentVariable("PATH")
    let buildDir = Path.GetDirectoryName(furstBin)
    Environment.SetEnvironmentVariable("PATH", $"{buildDir}:{env}")
    let result = runTool furstBin [ "run" ] fixture.Dir
    Environment.SetEnvironmentVariable("PATH", env)
    result

let cleanup (fixture: ProjectFixture) =
    try Directory.Delete(fixture.Dir, true) with _ -> ()
