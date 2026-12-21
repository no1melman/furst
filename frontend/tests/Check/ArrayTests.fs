module Furst.Tests.Check.ArrayTests

open Xunit
open Types
open Lowered
open Furst.Tests.CompileHelper

let private functionNamed name defs =
    defs |> List.pick (function TopFunction fn when fn.Name = name -> Some fn | _ -> None)

let private signature (fn: LoweredFunctionDef) =
    fn.Parameters |> List.map (_.Type >> typeName), typeName fn.ReturnType

let private signatureOf name (source: string) =
    match compileSource [ "main.fu", $"{source}\n\nlet main args = 0\n" ] with
    | Ok defs -> functionNamed name defs |> signature
    | Error e -> failwith $"expected it to compile: {e}"

[<Theory>]
[<InlineData("let f (n: i32) = [n; n + 1; 3]", "i32", "i32[3]")>]
[<InlineData("let f n = [n; 1uy]", "u8", "u8[2]")>]
[<InlineData("let f (n: i32) = [[n; 2]; [3; 4]; [5; 6]]", "i32", "i32[2][3]")>]
[<InlineData("let f (n: i32) = [b\"a\"; b\"bcd\"]", "i32", "Slice<u8>[2]")>]
[<InlineData("let f (n: i32) : i32[2] = [n; 2]", "i32", "i32[2]")>]
[<InlineData("let f (xs: i32[3]) = xs", "i32[3]", "i32[3]")>]
[<InlineData("let g (xs: i32[3]) = xs\n\nlet f xs = g xs", "i32[3]", "i32[3]")>]
[<InlineData("let f (b: bool) = b then [1; 2] | [3; 4]", "bool", "i32[2]")>]
[<InlineData("let f (b: bool) =\n  let xs : _[2] = [b; b]\n  xs", "bool", "bool[2]")>]
let ``An array's type is its element type and length`` (source: string, parameter: string, returns: string) =
    Assert.Equal(([ parameter ], returns), signatureOf "f" source)

[<Theory>]
[<InlineData("let f (n: u8) : u8[4] = Array.fill n", "u8", "u8[4]")>]
[<InlineData("let f n : u8[4] = Array.fill n", "u8", "u8[4]")>]
[<InlineData("let f n =\n  let xs : u8[4096] = Array.fill n\n  xs", "u8", "u8[4096]")>]
[<InlineData("let f (n: i32) : i32[2][3] = Array.fill (Array.fill n)", "i32", "i32[2][3]")>]
[<InlineData("let f (n: i32) = [Array.fill n; [1; 2]]", "i32", "i32[2][2]")>]
[<InlineData("let f (b: bool) = b then Array.fill 1 | [2; 3]", "bool", "i32[2]")>]
[<InlineData("let g (xs: i32[3]) = xs\n\nlet f n = g (Array.fill n)", "i32", "i32[3]")>]
[<InlineData("let f (n: i32) = Furst.Array.fill n\n\nlet g () : i32[3] = f 1", "i32", "i32[3]")>]
let ``Array.fill takes its size from what it's used as`` (source: string, parameter: string, returns: string) =
    Assert.Equal(([ parameter ], returns), signatureOf "f" source)

[<Fact>]
let ``Structs hold arrays and arrays hold structs`` () =
    let source = "struct Row {\n  cells: i32[2]\n}\n\nlet f (r: Row) = [r; Row { cells = r.cells }]"
    Assert.Equal(([ "Main.Row" ], "Main.Row[2]"), signatureOf "f" source)

[<Fact>]
let ``A nested function can use an array around it`` () =
    Assert.Equal(([ "unit" ], "i32[2]"), signatureOf "f" "let f () =\n  let xs = [1; 2]\n  let inner () = xs\n  inner ()")

[<Fact>]
let ``A top-level value can be an array`` () =
    Assert.Equal(([], "i32[3]"), signatureOf "table" "let table = [1; 2; 3]")

[<Fact>]
let ``A dependency's array types come from its manifest`` () =
    let source = "let f a b = Dep.Tables.pick a b\n\nlet main args = 0\n"
    match compileWithManifest [| "Dep.Tables.pick 2 i32[2][3] u8[4] Slice<i32[2]>" |] [ "main.fu", source ] with
    | Ok defs -> Assert.Equal(([ "u8[4]"; "Slice<i32[2]>" ], "i32[2][3]"), functionNamed "f" defs |> signature)
    | Error e -> Assert.Fail e
