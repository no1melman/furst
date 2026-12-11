module Furst.Tests.Check.RawPtrTests

open Xunit
open Types
open Ast
open Lowered
open Furst.Tests.CompileHelper

let private compiled (files: (string * string) list) =
    match compileUnsafeSource files with
    | Ok defs -> defs
    | Error e -> failwith $"expected it to compile: {e}"

let private functionNamed name defs =
    defs |> List.pick (function TopFunction fn when fn.Name = name -> Some fn | _ -> None)

let private signatureOf name (source: string) =
    let fn = compiled [ "main.fu", $"open Furst.Unsafe\n\n{source}\n\nlet main args = 0\n" ] |> functionNamed name
    fn.Parameters |> List.map (_.Type >> typeName), typeName fn.ReturnType

[<Theory>]
[<InlineData("let f (p: RawPtr<u8>) = RawPtr.isNull p", "RawPtr<u8>", "bool")>]
[<InlineData("let f (p: RawPtr<u8>) = RawPtr.offset p 1L", "RawPtr<u8>", "RawPtr<u8>")>]
[<InlineData("let f (p: RawPtr<u8>) = RawPtr.read p", "RawPtr<u8>", "u8")>]
[<InlineData("let f (p: RawPtr<u8>) = RawPtr.write p 1uy", "RawPtr<u8>", "unit")>]
[<InlineData("let f (p: RawPtr<u8>) = RawPtr.sizeOf p", "RawPtr<u8>", "u64")>]
[<InlineData("let f (p: RawPtr<u8>) : RawPtr<i64> = RawPtr.cast p", "RawPtr<u8>", "RawPtr<i64>")>]
[<InlineData("let f (p: RawPtr<RawPtr<u8>>) = RawPtr.read (RawPtr.read p)", "RawPtr<RawPtr<u8>>", "u8")>]
[<InlineData("let f p = RawPtr.read p + 1uy", "RawPtr<u8>", "u8")>]
[<InlineData("let f (p: RawPtr<_>) = RawPtr.read p + 1uy", "RawPtr<u8>", "u8")>]
let ``Operations are typed by the pointee`` (source: string, parameter: string, returns: string) =
    Assert.Equal(([ parameter ], returns), signatureOf "f" source)

[<Fact>]
let ``A later call can decide the pointee`` () =
    let source = "let isNil p = RawPtr.isNull p\n\nlet f (p: RawPtr<u8>) = isNil p"
    Assert.Equal(([ "RawPtr<u8>" ], "bool"), signatureOf "isNil" source)

[<Fact>]
let ``Each call has its own pointee`` () =
    let source = "let f (a: RawPtr<u8>) (b: RawPtr<i64>) = RawPtr.read a = 1uy && RawPtr.read b = 1L"
    Assert.Equal(([ "RawPtr<u8>"; "RawPtr<i64>" ], "bool"), signatureOf "f" source)

[<Fact>]
let ``Calls carry their type arguments under the full name`` () =
    let fn =
        compiled [ "main.fu", "open Furst.Unsafe\n\nlet f (p: RawPtr<u8>) : RawPtr<i64> = RawPtr.cast p\n\nlet main args = 0\n" ]
        |> functionNamed "f"
    match fn.Body with
    | [ { Expr = FunctionCallExpression call } ] ->
        Assert.Equal("Furst.Unsafe.RawPtr.cast", call.FunctionName)
        Assert.Equal<TypeDefinitions list>([ U8; I64 ], call.TypeArgs)
    | other -> Assert.Fail $"unexpected {other}"

[<Theory>]
[<InlineData("open Furst.Unsafe.RawPtr\n\nlet f (p: RawPtr<u8>) = read p")>]
[<InlineData("open Furst\n\nlet f (p: RawPtr<u8>) = Unsafe.RawPtr.read p")>]
[<InlineData("let f (p: RawPtr<u8>) = Furst.Unsafe.RawPtr.read p")>]
[<InlineData("open Furst.Unsafe\n\nlet f (p: RawPtr<u8>) =\n  let g (x: i32) = RawPtr.read p\n  g 1")>]
let ``Operations are reached like any other name`` (source: string) =
    let fn = compiled [ "main.fu", $"{source}\n\nlet main args = 0\n" ] |> functionNamed "f"
    Assert.Equal(U8, fn.ReturnType)

[<Fact>]
let ``A local function hides an opened operation`` () =
    let source = "open Furst.Unsafe.RawPtr\n\nlet read x = x + 1\n\nlet f x = read x\n\nlet main args = 0\n"
    Assert.Equal(I32, (compiled [ "main.fu", source ] |> functionNamed "f").ReturnType)

[<Fact>]
let ``A struct can point to itself`` () =
    let source = "struct Node {\n  next: RawPtr<Node>\n}\n\nlet f (n: Node) = n.next"
    Assert.Equal(([ "Main.Node" ], "RawPtr<Main.Node>"), signatureOf "f" source)

[<Fact>]
let ``A pointer crosses files`` () =
    let defs =
        compiled [
            "memory.fu", "open Furst.Unsafe\n\nlet first (p: RawPtr<u8>) = RawPtr.offset p 0L\n"
            "main.fu", "let f p = Memory.first p\n\nlet main args = 0\n"
        ]
    Assert.Equal(rawPtrTo U8, (functionNamed "f" defs).ReturnType)

[<Fact>]
let ``The type needs neither an open nor unsafe`` () =
    match compileSource [ "main.fu", "let keep (p: RawPtr<u8>) = p\n\nlet main args = 0\n" ] with
    | Ok defs -> Assert.Equal(rawPtrTo U8, (functionNamed "keep" defs).ReturnType)
    | Error e -> Assert.Fail e

[<Theory>]
[<InlineData("extern f (p: RawPtr<u8>) : RawPtr<i32>")>]
[<InlineData("extern f (p: RawPtr<RawPtr<u8>>) : unit")>]
let ``Pointers to C's own types cross into C`` (declaration: string) =
    compiled [ "main.fu", $"{declaration}\n\nlet main args = 0\n" ] |> ignore

[<Fact>]
let ``A dependency's pointer types come from its manifest`` () =
    let source = "let f x = Dep.Cell.get (Dep.Cell.create x)\n\nlet main args = 0\n"
    match compileWithManifest [| "Dep.Cell.create 1 RawPtr<Dep.Cell.Box> u8"; "Dep.Cell.get 1 u8 RawPtr<Dep.Cell.Box>" |] [ "main.fu", source ] with
    | Ok defs ->
        let fn = functionNamed "f" defs
        Assert.Equal<TypeDefinitions list>([ U8 ], fn.Parameters |> List.map _.Type)
        Assert.Equal(U8, fn.ReturnType)
    | Error e -> Assert.Fail e

[<Theory>]
[<InlineData("let f (s: Slice<u8>) = Unsafe.ptr s", "Slice<u8>", "RawPtr<u8>")>]
[<InlineData("let f (s: Slice<i64>) = Furst.Unsafe.ptr s", "Slice<i64>", "RawPtr<i64>")>]
[<InlineData("let f (s: Slice<u8>) = ptr s", "Slice<u8>", "RawPtr<u8>")>]
[<InlineData("let f (n: i32) = RawPtr.read (Unsafe.ptr b\"A\")", "i32", "u8")>]
let ``Unsafe.ptr points at a slice's first element`` (source: string, parameter: string, returns: string) =
    Assert.Equal(([ parameter ], returns), signatureOf "f" source)
