module Furst.Tests.Check.SliceTests

open Xunit
open Types
open Ast
open Lowered
open Furst.Tests.CompileHelper

let private compiled (source: string) =
    match compileSource [ "main.fu", $"{source}\n\nlet main args = 0\n" ] with
    | Ok defs -> defs
    | Error e -> failwith $"expected it to compile: {e}"

let private functionNamed name defs =
    defs |> List.pick (function TopFunction fn when fn.Name = name -> Some fn | _ -> None)

let private signatureOf name (source: string) =
    let fn = compiled source |> functionNamed name
    fn.Parameters |> List.map (_.Type >> typeName), typeName fn.ReturnType

[<Fact>]
let ``A byte string is a slice of bytes`` () =
    Assert.Equal(([ "unit" ], "Slice<u8>"), signatureOf "greeting" "let greeting () = b\"hi\"")

[<Fact>]
let ``The literal keeps its bytes`` () =
    match (compiled "let greeting () = b\"hi\\n\"" |> functionNamed "greeting").Body with
    | [ { Expr = LiteralExpression (BytesLiteral bytes) } ] -> Assert.Equal<byte[]>([| 104uy; 105uy; 10uy |], bytes)
    | other -> Assert.Fail $"unexpected body {other}"

[<Theory>]
[<InlineData("let f (s: Slice<u8>) = s", "Slice<u8>", "Slice<u8>")>]
[<InlineData("let f (s: Slice<u8>) : Slice<u8> = b\"\"", "Slice<u8>", "Slice<u8>")>]
[<InlineData("let f (s: Slice<Slice<i64>>) = s", "Slice<Slice<i64>>", "Slice<Slice<i64>>")>]
[<InlineData("let f (s: Slice<_>) =\n  let t : Slice<u8> = s\n  0", "Slice<u8>", "i32")>]
let ``Slice types are written like RawPtr`` (source: string, parameter: string, returns: string) =
    Assert.Equal(([ parameter ], returns), signatureOf "f" source)

[<Fact>]
let ``A byte string can be passed to a function taking a slice`` () =
    Assert.Equal(([ "unit" ], "i32"), signatureOf "g" "let f (s: Slice<u8>) = 0\n\nlet g () = f b\"x\"")

[<Fact>]
let ``A dependency's slice types come from its manifest`` () =
    let source = "let f s = Dep.Text.trim s\n\nlet main args = 0\n"
    match compileWithManifest [| "Dep.Text.trim 1 Slice<u8> Slice<u8>" |] [ "main.fu", source ] with
    | Ok defs ->
        let fn = functionNamed "f" defs
        Assert.Equal(([ "Slice<u8>" ], "Slice<u8>"), (fn.Parameters |> List.map (_.Type >> typeName), typeName fn.ReturnType))
    | Error e -> Assert.Fail e

[<Theory>]
[<InlineData("let f (s: Slice<u8>) = Slice.length s", "Slice<u8>", "i64")>]
[<InlineData("let f (s: Slice<u8>) = Furst.Slice.length s", "Slice<u8>", "i64")>]
[<InlineData("open Furst\n\nlet f (s: Slice<u8>) = Slice.length s", "Slice<u8>", "i64")>]
[<InlineData("let f (s: Slice<i64>) = Slice.length s + 1L", "Slice<i64>", "i64")>]
[<InlineData("let f (n: i64) = n + Slice.length b\"abc\"", "i64", "i64")>]
let ``Slice.length is an i64 for any element type`` (source: string, parameter: string, returns: string) =
    Assert.Equal(([ parameter ], returns), signatureOf "f" source)

[<Fact>]
let ``Slice.length calls carry their full name`` () =
    match (compiled "let f (s: Slice<u8>) = Slice.length s" |> functionNamed "f").Body with
    | [ { Expr = FunctionCallExpression call } ] -> Assert.Equal("Furst.Slice.length", call.FunctionName)
    | other -> Assert.Fail $"unexpected body {other}"

[<Fact>]
let ``A module of the project's own beats the built-in one`` () =
    let defs =
        match compileSource [ "slice.fu", "mod Slice\n\nlet length (x: i32) = x\n"; "main.fu", "let f () = Slice.length 3\n\nlet main args = 0\n" ] with
        | Ok defs -> defs
        | Error e -> failwith $"expected it to compile: {e}"
    match (functionNamed "f" defs).Body with
    | [ { Expr = FunctionCallExpression call } ] -> Assert.Equal("Slice.length", call.FunctionName)
    | other -> Assert.Fail $"unexpected body {other}"

[<Theory>]
[<InlineData("let f (s: Slice<u8>) = Slice.itemOr 0uy 0L s", "Slice<u8>", "u8")>]
[<InlineData("let f (s: Slice<i64>) = Slice.itemOr 0L 2L s + 1L", "Slice<i64>", "i64")>]
[<InlineData("let f (i: i64) = Slice.itemOr 0uy i b\"abc\"", "i64", "u8")>]
[<InlineData("let f (s: Slice<Slice<u8>>) = Slice.itemOr b\"\" 0L s", "Slice<Slice<u8>>", "Slice<u8>")>]
let ``Slice.itemOr gives an element of the slice`` (source: string, parameter: string, returns: string) =
    Assert.Equal(([ parameter ], returns), signatureOf "f" source)

[<Fact>]
let ``The fallback says what the slice holds`` () =
    Assert.Equal(([ "Slice<u8>" ], "u8"), signatureOf "f" "let f s = Slice.itemOr 0uy 0L s")

[<Theory>]
[<InlineData("let f (xs: i32[3]) = Slice.itemOr 0 1L (Slice.ofArray xs)", "i32[3]", "i32")>]
[<InlineData("let f (n: u8) = Slice.length (Slice.ofArray [n; 2uy])", "u8", "i64")>]
[<InlineData("let f n =\n  let s : Slice<u8> = Slice.ofArray [n]\n  0", "u8", "i32")>]
[<InlineData("let f (xs: i32[2][3]) =\n  let row = Slice.itemOr [0; 0] 1L (Slice.ofArray xs)\n  row", "i32[2][3]", "i32[2]")>]
[<InlineData("let f (n: i32) =\n  let g (xs: i32[4]) = Slice.length (Slice.ofArray xs)\n  g (Array.fill n)", "i32", "i64")>]
let ``Slice.ofArray gives a slice of the array's elements`` (source: string, parameter: string, returns: string) =
    Assert.Equal(([ parameter ], returns), signatureOf "f" source)

[<Theory>]
[<InlineData("let f (s: Slice<u8>) = Slice.clamp 0L 3L s", "Slice<u8>", "Slice<u8>")>]
[<InlineData("let f (s: Slice<i64>) = Slice.length (Slice.clamp 1L 2L s)", "Slice<i64>", "i64")>]
[<InlineData("let f (n: i64) = Slice.clamp n (n + 3L) b\"abc\"", "i64", "Slice<u8>")>]
[<InlineData("let f (xs: i32[4]) = Slice.itemOr 0 0L (Slice.clamp 1L 2L (Slice.ofArray xs))", "i32[4]", "i32")>]
let ``Slice.clamp gives a slice of the same elements`` (source: string, parameter: string, returns: string) =
    Assert.Equal(([ parameter ], returns), signatureOf "f" source)
