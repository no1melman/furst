module Furst.Tests.Compile.IndentedRowTests

open Xunit
open Furst.Tests.CompileHelper

let private strayRowMessage = "unexpected indented row; only `let` and `mod` rows open a block"

[<Theory>]
[<InlineData("let main args =\n  let x = 1\n  x\n    + 41\n")>]
[<InlineData("let f a =\n  a + 1\n\nlet main args =\n  f 1\n    f 2\n")>]
[<InlineData("let f (a: bool) =\n  a then 1 | 2\n    3\n")>]
[<InlineData("open Foo\n  let y = 1\n")>]
[<InlineData("lib Foo\n  let y = 1\n")>]
[<InlineData("struct Pair { a: i32 }\n  let y = 1\n")>]
let ``A row indented under a row that opens no block is an error`` (source: string) =
    match compileSource [ "main.fu", source ] with
    | Ok _ -> Assert.Fail "expected a compile error"
    | Error e -> Assert.Contains(strayRowMessage, e)

[<Theory>]
[<InlineData("struct Pair {\n  a: i32\n}\n\nlet f x =\n  Pair {\n    a = x\n  }\n")>]
[<InlineData("mod Numbers =\n  let one = 1\n")>]
[<InlineData("private let f x =\n  x + 1\n")>]
let ``Multi-row structs, modules and private functions still compile`` (source: string) =
    match compileSource [ "main.fu", source ] with
    | Ok _ -> ()
    | Error e -> Assert.Fail e
