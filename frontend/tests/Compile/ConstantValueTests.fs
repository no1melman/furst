module Furst.Tests.Compile.ConstantValueTests

open Xunit
open Furst.Tests.CompileHelper

let private compileError (source: string) =
    match compileSource [ "main.fu", source ] with
    | Ok _ -> failwith "expected a compile error"
    | Error e -> e

[<Fact>]
let ``A function call in a top-level value is an error at the call`` () =
    let e = compileError "let f a =\n  a + 1\n\nlet x = 2 + f 1\n"
    Assert.Contains("top-level value 'x' must be a constant", e)
    Assert.Contains("line 4, column 13", e)
    Assert.Contains("`let x () = ...`", e)

[<Fact>]
let ``A user-defined operator in a top-level value is an error`` () =
    let e = compileError "let (//) a b =\n  a + b\n\nlet x = 1 // 2\n"
    Assert.Contains("top-level value 'x' must be a constant", e)

[<Fact>]
let ``A call inside a struct field of a top-level value is an error`` () =
    let e = compileError "struct Pair {\n  a: i32\n}\n\nlet f a =\n  a + 1\n\nlet p = Pair { a = f 1 }\n"
    Assert.Contains("top-level value 'p' must be a constant", e)

[<Fact>]
let ``A call in a top-level value inside a module is an error`` () =
    let e = compileError "mod Numbers\n\nlet f a =\n  a + 1\n\nlet x = f 1\n"
    Assert.Contains("top-level value 'x' must be a constant", e)

[<Fact>]
let ``Operators, conversions, then, structs and other constants are allowed`` () =
    let source = "struct Pair {\n  a: i32\n}\n\nlet one = 1\nlet two = one + 1\nlet wide = i64 two\nlet pick = two > one then 3 | 4\nlet p = Pair { a = two }\nlet field = p.a\n"
    match compileSource [ "main.fu", source ] with
    | Ok _ -> ()
    | Error e -> Assert.Fail e

[<Fact>]
let ``A local value can call functions`` () =
    match compileSource [ "main.fu", "let f a =\n  a + 1\n\nlet g () =\n  let x = f 1\n  x\n" ] with
    | Ok _ -> ()
    | Error e -> Assert.Fail e
