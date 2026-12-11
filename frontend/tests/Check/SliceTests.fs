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
