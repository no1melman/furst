module Furst.Tests.Check.LocalityErrorTests

open Xunit
open Furst.Tests.CompileHelper

let private errorFrom result =
    match result with
    | Ok _ -> failwith "expected a compile error"
    | Error e -> e

let private errorIn (source: string) =
    compileUnsafeSource [ "main.fu", $"{source}\n\nlet main args = 0\n" ] |> errorFrom

[<Theory>]
[<InlineData("let f () =\n  let buf = [1; 2]\n  Slice.ofArray buf", "'buf' at line 3, column 3")>]
[<InlineData("let f (buf: i32[2]) = Slice.ofArray buf", "'buf' at line 1, column 23")>]
[<InlineData("let f () = Slice.ofArray [1; 2]", "the array from line 1, column 26 at line 1, column 12")>]
[<InlineData("let f () =\n  let buf = [1; 2]\n  let s = Slice.ofArray buf\n  let t = s\n  t", "'buf' at line 5, column 3")>]
[<InlineData("let f (b: bool) =\n  let buf = [1uy]\n  b then b\"x\"\n  | Slice.ofArray buf", "'buf' at line 4, column 5")>]
[<InlineData("let f (b: bool) =\n  let buf = [1uy]\n  let s = b then b\"x\" | Slice.ofArray buf\n  s", "'buf' at line 4, column 3")>]
[<InlineData("let f () =\n  let buf = [1; 2]\n  [Slice.ofArray buf]", "'buf' at line 3, column 3")>]
[<InlineData("let table = [1; 2]\n\nlet f () = Slice.ofArray table", "'Main.table' at line 3, column 12")>]
let ``A slice of an array in the function can't be returned`` (source: string, message: string) =
    Assert.Contains($"'f' can't return a slice of {message}: the array is gone once 'f' returns", errorIn source)

[<Theory>]
[<InlineData("let f () =\n  let buf = [1uy]\n  Header { body = Slice.ofArray buf; used = 1L }", "'buf'")>]
[<InlineData("let f () =\n  let buf = [1uy]\n  let h = Header { body = Slice.ofArray buf; used = 1L }\n  h.body", "'buf'")>]
[<InlineData("let f (r: Row) = Slice.ofArray r.cells", "'r.cells'")>]
let ``A struct holding a local slice is local`` (source: string, array: string) =
    let structs = "struct Header {\n  body: Slice<u8>\n  used: i64\n}\n\nstruct Row {\n  cells: i32[2]\n}\n\n"
    Assert.Contains($"'f' can't return a slice of {array} at", errorIn (structs + source))

[<Theory>]
[<InlineData("let f () =\n  let buf = [1uy]\n  let m = Message { title = b\"x\"; body = Slice.ofArray buf }\n  m.body")>]
[<InlineData("let f () =\n  let buf = [1uy]\n  let m = Message { title = b\"x\"; body = Slice.ofArray buf }\n  m")>]
[<InlineData("let f (b: bool) =\n  let buf = [1uy]\n  let m = b then Message { title = b\"x\"; body = b\"z\" } | Message { title = Slice.ofArray buf; body = b\"z\" }\n  m.title")>]
[<InlineData("let same (m: Message) = m\n\nlet f () =\n  let buf = [1uy]\n  let m = same (Message { title = b\"x\"; body = Slice.ofArray buf })\n  m.title")>]
[<InlineData("let f () =\n  let buf = [1uy]\n  let ms = [Message { title = b\"x\"; body = Slice.ofArray buf }]\n  let m = Slice.itemOr (Message { title = b\"\"; body = b\"\" }) 0L (Slice.ofArray ms)\n  m.title")>]
let ``A field that may view a local array can't be returned`` (source: string) =
    let message = "struct Message {\n  title: Slice<u8>\n  body: Slice<u8>\n}\n\n"
    Assert.Contains("'f' can't return a slice of '", errorIn (message + source))

[<Theory>]
[<InlineData("let pick (s: Slice<u8>) = s\n\nlet f () =\n  let buf = [1uy]\n  pick (Slice.ofArray buf)")>]
[<InlineData("let f () =\n  let buf = [1uy]\n  Slice.clamp 0L 0L (Slice.ofArray buf)")>]
[<InlineData("let f () =\n  let buf = [1uy]\n  Slice.itemOr b\"\" 0L (Slice.ofArray [Slice.ofArray buf])")>]
[<InlineData("let f () =\n  let buf = [1uy]\n  let s = Slice.ofArray buf\n  let inner () = s\n  inner ()")>]
[<InlineData("let f () : Slice<u8>[4] =\n  let buf = [1uy]\n  Array.fill (Slice.ofArray buf)")>]
let ``A call given a local slice gives a local result`` (source: string) =
    Assert.Contains("'f' can't return a slice of", errorIn source)

[<Fact>]
let ``A dependency's call given a local slice gives a local result`` () =
    let source = "let f () =\n  let buf = [1uy]\n  Dep.Text.trim (Slice.ofArray buf)\n\nlet main args = 0\n"
    let error = compileWithManifest [| "Dep.Text.trim 1 Slice<u8> Slice<u8>" |] [ "main.fu", source ] |> errorFrom
    Assert.Contains("'f' can't return a slice of 'buf' at line 3, column 3", error)

[<Fact>]
let ``A nested function can't return a slice of an array around it`` () =
    let source = "let f () =\n  let buf = [1; 2]\n  let inner () = Slice.ofArray buf\n  Slice.length (inner ())"
    Assert.Contains("'inner' can't return a slice of 'buf' at line 3, column 18", errorIn source)

[<Theory>]
[<InlineData("let rec f (s: Slice<i32>) (n: i32) : i32 =\n  let buf = [n]\n  n = 0 then 0\n  | f (Slice.ofArray buf) (n - 1)", "'buf' to its own tail call at line 4, column 7")>]
[<InlineData("let rec f (s: Slice<i32>) (n: i32) : i32 =\n  f (Slice.ofArray [n]) (n - 1)", "the array from line 2, column 20 to its own tail call at line 2, column 5")>]
let ``A self tail call can't take a slice of this round's array`` (source: string, message: string) =
    Assert.Contains($"'f' can't pass a slice of {message}: the next round reuses the array's memory", errorIn source)
