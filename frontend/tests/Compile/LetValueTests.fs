module Furst.Tests.Compile.LetValueTests

open Xunit
open Furst.Tests.CompileHelper

let private compileError (source: string) =
    match compileSource [ "main.fu", source ] with
    | Ok _ -> failwith "expected a compile error"
    | Error e -> e

[<Fact>]
let ``A top-level value with several rows is an error`` () =
    let e = compileError "let x =\n  let y = true\n  42\n"
    Assert.Contains("the value of 'x' must be a single expression", e)

[<Fact>]
let ``A local value with several rows is an error`` () =
    let e = compileError "let f a =\n  let r =\n    let t = a\n    t + 1\n  r\n"
    Assert.Contains("the value of 'r' must be a single expression", e)

[<Fact>]
let ``A value both inline and indented is an error`` () =
    let e = compileError "let x = 1\n  2\n"
    Assert.Contains("'x' has both an inline value and an indented value", e)

[<Fact>]
let ``A then value on continuation rows is a single expression`` () =
    let source = "let f (a: bool) =\n  let r =\n    a then 1\n    | 2\n  r\n"
    match compileSource [ "main.fu", source ] with
    | Ok _ -> ()
    | Error e -> Assert.Fail e
