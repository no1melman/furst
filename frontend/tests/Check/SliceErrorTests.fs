module Furst.Tests.Check.SliceErrorTests

open Xunit
open Furst.Tests.CompileHelper

let private errorIn (source: string) =
    match compileUnsafeSource [ "main.fu", $"{source}\n\nlet main args = 0\n" ] with
    | Ok _ -> failwith "expected a compile error"
    | Error e -> e

[<Theory>]
[<InlineData("let f (s: Slice) = 0", "`Slice` needs a type argument, e.g. `Slice<u8>`")>]
[<InlineData("let f (s: Slice<u8, u8>) = 0", "`Slice` takes one type argument")>]
[<InlineData("let f (s: Slice<unit>) = 0", "`unit` has no size, so `Slice<unit>` can't exist")>]
[<InlineData("let f (s: Slice<Missing>) = 0", "unknown type 'Missing'")>]
[<InlineData("let keep (s: Slice<_>) = 0", "nothing says what this slice holds; annotate it, e.g. `Slice<u8>`")>]
[<InlineData("struct Slice {\n  x: i32\n}", "'Slice' is a built-in type")>]
let ``A malformed slice type is an error`` (source: string, message: string) =
    Assert.Contains(message, errorIn source)

[<Theory>]
[<InlineData("let f () = b\"a\" = b\"a\"", "needs a number, char or bool, got Slice<u8>")>]
[<InlineData("let f () = b\"a\" + b\"b\"", "needs a numeric type, got Slice<u8>")>]
[<InlineData("let f () : Slice<i32> = b\"a\"", "annotated as Slice<i32> but has type Slice<u8>")>]
[<InlineData("let f (n: i32) = n\n\nlet g () = f b\"a\"", "Slice<u8>")>]
let ``A byte string is not a number`` (source: string, message: string) =
    Assert.Contains(message, errorIn source)

[<Fact>]
let ``A slice can't cross into C`` () =
    Assert.Contains("'write': `Slice<u8>` can't cross into C", errorIn "extern write (s: Slice<u8>) : i32")

[<Theory>]
[<InlineData("let f () = Slice.length 5", "got i32")>]
[<InlineData("let f (p: RawPtr<u8>) = Slice.length p", "got RawPtr<u8>")>]
[<InlineData("let f (s: Slice<u8>) : i32 = Slice.length s", "i64")>]
[<InlineData("let f s = Slice.length s", "nothing says what this slice holds; annotate it, e.g. `Slice<u8>`")>]
let ``A misused Slice.length is a type error`` (source: string, message: string) =
    Assert.Contains(message, errorIn source)

[<Theory>]
[<InlineData("let f (s: Slice<u8>) = Slice.itemOr 0uy 0 s", "expected i64, got i32")>]
[<InlineData("let f (s: Slice<u8>) = Slice.itemOr 0 0L s", "u8")>]
[<InlineData("let f () = Slice.itemOr 0 0L 5", "got i32")>]
[<InlineData("let f (s: Slice<u8>) : i32 = Slice.itemOr 0uy 0L s", "u8")>]
[<InlineData("let f x s = Slice.itemOr x 0L s", "nothing says what this slice holds; annotate it, e.g. `Slice<u8>`")>]
let ``A misused Slice.itemOr is a type error`` (source: string, message: string) =
    Assert.Contains(message, errorIn source)

[<Theory>]
[<InlineData("let f () = Slice.length (Slice.ofArray 5)", "got i32")>]
[<InlineData("let f (s: Slice<u8>) = Slice.length (Slice.ofArray s)", "Slice<u8>")>]
[<InlineData("let f (xs: i32[2]) =\n  let s : Slice<u8> = Slice.ofArray xs\n  0", "annotated as Slice<u8> but has type Slice<i32>")>]
[<InlineData("let f () = Slice.length (Slice.ofArray (Array.fill 0))", "nothing says how long this array is")>]
[<InlineData("let f xs = Slice.length (Slice.ofArray xs)", "nothing says what this slice holds")>]
[<InlineData("let s = Slice.ofArray [1; 2]", "top-level value 's' must be a constant")>]
let ``A misused Slice.ofArray is an error`` (source: string, message: string) =
    Assert.Contains(message, errorIn source)

[<Theory>]
[<InlineData("let f (s: Slice<u8>) = Slice.clamp 0 3L s", "expected i64, got i32")>]
[<InlineData("let f (s: Slice<u8>) = Slice.clamp 0L 3 s", "expected i64, got i32")>]
[<InlineData("let f (xs: i32[2]) = Slice.length (Slice.clamp 0L 1L xs)", "i32[2]")>]
[<InlineData("let f (s: Slice<u8>) : Slice<i32> = Slice.clamp 0L 1L s", "annotated as Slice<i32> but has type Slice<u8>")>]
let ``A misused Slice.clamp is a type error`` (source: string, message: string) =
    Assert.Contains(message, errorIn source)
