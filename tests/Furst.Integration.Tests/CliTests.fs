module Furst.Integration.CliTests

open System.IO
open Xunit
open Furst.Integration.TestHelper

let private version = File.ReadAllText(Path.Combine(projectRoot, "VERSION")).Trim()

[<Theory>]
[<InlineData("version")>]
[<InlineData("-V")>]
let ``furst version prints the version`` (flag: string) =
    let result = furst [ flag ] projectRoot
    Assert.Equal(0, result.ExitCode)
    Assert.Equal($"furst {version}", result.Stdout.Trim())

[<Fact>]
let ``furst on its own prints the usage`` () =
    Assert.Contains("USAGE: furst", (furst [] projectRoot).Stdout)
