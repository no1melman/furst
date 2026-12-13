module Furst.Integration.ProgramTests

open System.IO
open System.Text.RegularExpressions
open Xunit
open Furst.Integration.TestHelper

let private programsDir = Path.Combine(projectRoot, "tests", "programs")

let private collapseSpaces (text: string) = Regex.Replace(text, @"\s+", " ")

let private stripAnsi (text: string) = Regex.Replace(text, @"\x1b\[[0-9;]*m", "")

let private copyToTemp (source: string) =
    let target = newTempDir "furst-program-"
    for file in Directory.GetFiles(source, "*", SearchOption.AllDirectories) do
        let copy = Path.Combine(target, Path.GetRelativePath(source, file))
        Directory.CreateDirectory(Path.GetDirectoryName copy) |> ignore
        File.Copy(file, copy)
    target

let programs () =
    let data = TheoryData<string>()
    for expected in Directory.GetFiles(programsDir, "expected.txt", SearchOption.AllDirectories) |> Array.sort do
        data.Add(Path.GetRelativePath(programsDir, Path.GetDirectoryName expected))
    data

/// expected.txt: `exit N`, then lines the output must contain. The CLI wraps long lines, and colours each wrapped line
/// when it detects CI, so colour codes are stripped and whitespace collapsed.
[<Theory>]
[<MemberData(nameof programs)>]
let ``Program behaves as its expected.txt says`` (program: string) =
    let dir = copyToTemp (Path.Combine(programsDir, program))
    let expected = File.ReadAllLines(Path.Combine(dir, "expected.txt"))
    let args = if File.Exists(Path.Combine(dir, "furst.yaml")) then [ "run" ] else [ "run"; "./main.fu" ]
    let result = furst args dir
    Directory.Delete(dir, true)
    let output = stripAnsi (result.Stdout + result.Stderr)
    Assert.True(($"exit {result.ExitCode}" = expected.[0]), $"expected {expected.[0]}, got exit {result.ExitCode}\n{output}")
    for line in Array.tail expected do
        Assert.Contains(collapseSpaces line, collapseSpaces output)
