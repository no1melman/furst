module Furst.Integration.LibraryTests

open System.IO
open Xunit
open Furst.Integration.TestHelper

[<Fact>]
let ``Library project builds successfully`` () =
    let fixture = createLibraryProject "mylib" "MyLib" [
        "utils.fu", """
let double x =
  x + x
"""
    ]
    let result = buildProject fixture
    cleanup fixture
    Assert.Equal(0, result.ExitCode)

let private symbolsOf (fixture: ProjectFixture) =
    let result = runTool "nm" [ Path.Combine("bin", $"lib{fixture.Name}.a") ] fixture.Dir
    Assert.Equal(0, result.ExitCode)
    result.Stdout.Split('\n') |> Array.map (fun line -> line.Split(' ', System.StringSplitOptions.RemoveEmptyEntries))
    |> Array.choose (function
        | [| _; kind; name |] -> Some (name, kind)
        | _ -> None)
    |> Map.ofArray

[<Fact>]
let ``Library archive exports public functions, keeps private and nested ones local, and keeps main mangled`` () =
    let fixture = createLibraryProject "mylib" "MyLib" [
        "utils.fu", """
private let helper x =
  x + 1

let main x =
  helper x

let double x =
  let twice y =
    y + y
  twice x
"""
    ]
    let result = buildProject fixture
    let symbols = if result.ExitCode = 0 then symbolsOf fixture else Map.empty
    cleanup fixture
    Assert.True((result.ExitCode = 0), result.Stdout + result.Stderr)
    Assert.Equal(Some "T", Map.tryFind "MyLib__Utils__double" symbols)
    Assert.Equal(Some "T", Map.tryFind "MyLib__Utils__main" symbols)
    Assert.Equal(Some "t", Map.tryFind "MyLib__Utils__helper" symbols)
    Assert.Equal(Some "t", Map.tryFind "MyLib__Utils__double$twice" symbols)
    Assert.False(symbols.ContainsKey "furst_main")

[<Fact>]
let ``Executable with a library dependency builds and runs from directories with spaces`` () =
    let root = createSpacedTempDir ()
    createProjectAt (Path.Combine(root, "my lib")) "mylib" "type: library\nlibrary:\n  name: MyLib" [
        "utils.fu", """
let main x =
  x + 1
"""
    ] |> ignore
    let app = createProjectAt (Path.Combine(root, "my app")) "myapp" "type: executable\ndependencies:\n  - path: ../my lib" [
        "main.fu", """
let main args =
  42
"""
    ]
    let result = runProject app
    cleanup { Dir = root; Name = "root" }
    Assert.True((result.ExitCode = 42), $"exit {result.ExitCode}: {result.Stdout}{result.Stderr}")
