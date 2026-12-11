module Furst.Tests.Check.ExternTests

open Xunit
open Types
open Lowered
open Furst.Tests.CompileHelper

let private compiled (files: (string * string) list) =
    match compileUnsafeSource files with
    | Ok defs -> defs
    | Error e -> failwith $"expected it to compile: {e}"

[<Fact>]
let ``Extern lowers with its symbol, module and written types`` () =
    let defs = compiled [ "posix.fu", "private extern \"write\" cWrite (fd: i32) (count: u64) : i64\n"; "main.fu", "let main args = 0\n" ]
    match defs with
    | TopExtern ext :: _ ->
        Assert.Equal("cWrite", ext.Name)
        Assert.Equal("write", ext.Symbol)
        Assert.Equal(ModulePath [ "Posix" ], ext.ModulePath)
        Assert.Equal<TypeDefinitions list>([ I32; U64 ], ext.Parameters |> List.map _.Type)
        Assert.Equal(I64, ext.ReturnType)
        Assert.Equal(Visibility.Private, ext.Visibility)
    | other -> Assert.Fail $"unexpected {other}"

[<Theory>]
[<InlineData("extern abs (n: i32) : i32\n\nlet main args = abs 1\n")>]
[<InlineData("extern getpid () : i32\n\nlet main args = getpid ()\n")>]
[<InlineData("mod Posix\n  extern abs (n: i32) : i32\n  let distance a b = abs (a - b)\n\nlet main args = Posix.abs (Posix.distance 1 2)\n")>]
[<InlineData("extern exit (code: i32) : unit\n\nlet main args =\n  exit 3\n  0\n")>]
[<InlineData("extern f (a: i8) (b: i16) (c: i32) (d: i64) (e: u8) (f: u16) (g: u32) (h: u64) (i: float) (j: double) (k: bool) : bool\n\nlet main args = 0\n")>]
let ``Externs are called like functions`` (source: string) =
    compiled [ "main.fu", source ] |> ignore

[<Fact>]
let ``A public extern is visible to later files of its project`` () =
    compiled [ "posix.fu", "extern abs (n: i32) : i32\n"; "main.fu", "let main args = Posix.abs 1\n" ] |> ignore

[<Fact>]
let ``The argument types of an extern are inferred at the call`` () =
    let defs = compiled [ "main.fu", "extern toupper (c: i64) : i64\n\nlet f x = toupper x\n\nlet main args = 0\n" ]
    let f = defs |> List.pick (function TopFunction fn when fn.Name = "f" -> Some fn | _ -> None)
    Assert.Equal<TypeDefinitions list>([ I64 ], f.Parameters |> List.map _.Type)
    Assert.Equal(I64, f.ReturnType)

[<Fact>]
let ``Two modules may declare the same C function with the same types`` () =
    compiled [ "a.fu", "private extern abs (n: i32) : i32\n"; "b.fu", "private extern abs (n: i32) : i32\n"; "main.fu", "let main args = 0\n" ] |> ignore
