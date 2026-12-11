module Furst.Tests.Check.RawPtrErrorTests

open Xunit
open Furst.Tests.CompileHelper

let private errorOf (result: Result<'a, string>) =
    match result with
    | Ok _ -> failwith "expected a compile error"
    | Error e -> e

let private errorIn (source: string) =
    compileUnsafeSource [ "main.fu", $"open Furst.Unsafe\n\n{source}\n\nlet main args = 0\n" ] |> errorOf

let private unknownPointee = "nothing says what this pointer points to; annotate it, e.g. `RawPtr<u8>`"

[<Theory>]
[<InlineData("let f () =\n  let p = RawPtr.null ()\n  0", " at line 4, column 11")>]
[<InlineData("let f (p: RawPtr<u8>) =\n  let q = RawPtr.cast p\n  0", " at line 4, column 11")>]
[<InlineData("let isNil p = RawPtr.isNull p", " at line 3, column 15")>]
[<InlineData("let keep (p: RawPtr<_>) = 0", "")>]
[<InlineData("let keep (p: RawPtr<RawPtr<_>>) = 0", "")>]
let ``An unknown pointee is an error`` (source: string, place: string) =
    Assert.Contains($"{unknownPointee}{place}", errorIn source)

[<Theory>]
[<InlineData("let f (p: RawPtr<unit>) = 0")>]
[<InlineData("let f () =\n  let p = RawPtr.null ()\n  RawPtr.write p ()")>]
[<InlineData("extern f (p: RawPtr<unit>) : i32")>]
[<InlineData("struct Box {\n  p: RawPtr<unit>\n}")>]
let ``A pointer to unit is an error`` (source: string) =
    Assert.Contains("`unit` has no size, so `RawPtr<unit>` can't exist; use `RawPtr<u8>` and `RawPtr.cast`", errorIn source)

[<Theory>]
[<InlineData("let f (p: RawPtr) = 0", "`RawPtr` needs a type argument, e.g. `RawPtr<u8>`")>]
[<InlineData("let f (p: RawPtr<u8, u8>) = 0", "`RawPtr` takes one type argument")>]
[<InlineData("let f (p: RawPtr<Missing>) = 0", "unknown type 'Missing'")>]
[<InlineData("struct RawPtr {\n  x: i32\n}", "'RawPtr' is a built-in type")>]
[<InlineData("struct Node {\n  next: RawPtr<_>\n}", "field 'next' of struct 'Node' needs a written type")>]
[<InlineData("struct Node {\n  next: Main.Node\n}", "struct 'Node' cannot contain itself by value (field 'next')")>]
let ``A malformed pointer type is an error`` (source: string, message: string) =
    Assert.Contains(message, errorIn source)

[<Theory>]
[<InlineData("let f (p: RawPtr<u8>) = RawPtr.write p 1", "expected u8, got i32")>]
[<InlineData("let f (p: RawPtr<u8>) = RawPtr.offset p 1", "expected i64, got i32")>]
[<InlineData("let f (p: RawPtr<u8>) = RawPtr.read 5", "got i32")>]
[<InlineData("let f (p: RawPtr<u8>) : RawPtr<i32> = p", "annotated as RawPtr<i32> but has type RawPtr<u8>")>]
[<InlineData("let f (p: RawPtr<u8>) = p + p", "needs a numeric type, got RawPtr<u8>")>]
[<InlineData("let f () =\n  let g = RawPtr.isNull\n  0", "function type not representable as a value")>]
let ``A misused operation is a type error`` (source: string, message: string) =
    Assert.Contains(message, errorIn source)

[<Fact>]
let ``A pointer to a struct can't cross into C yet`` () =
    let error = errorIn "struct Point {\n  x: i32\n}\n\nextern f (p: RawPtr<Point>) : i32"
    Assert.Contains("'f': `RawPtr<Point>` can't cross into C", error)

[<Theory>]
[<InlineData("open Furst.Unsafe\n", "`open Furst.Unsafe` at line 1, column 1")>]
[<InlineData("open Furst.Unsafe.RawPtr\n", "`open Furst.Unsafe.RawPtr` at line 1, column 1")>]
[<InlineData("mod Memory\n  open Furst.Unsafe\n  let one () = 1\n", "`open Furst.Unsafe` at line 2, column 3")>]
[<InlineData("let f (p: RawPtr<u8>) = Furst.Unsafe.RawPtr.read p\n", "`Furst.Unsafe.RawPtr.read` at line 1, column 25")>]
[<InlineData("open Furst\n\nlet f (p: RawPtr<u8>) = Unsafe.RawPtr.read p\n", "`Furst.Unsafe.RawPtr.read` at line 3, column 25")>]
[<InlineData("let f () = Unsafe.ptr b\"x\"\n", "`Furst.Unsafe.ptr` at line 1, column 12")>]
let ``Operations need unsafe however they are reached`` (source: string, offender: string) =
    let error = compileSource [ "main.fu", $"{source}\nlet main args = 0\n" ] |> errorOf
    Assert.Contains($"{offender} needs a project with `unsafe: true` in its furst.yaml", error)
