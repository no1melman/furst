module Furst.Tests.Check.LocalityTests

open Xunit
open Furst.Tests.CompileHelper

let private compiles (source: string) =
    match compileUnsafeSource [ "main.fu", $"{source}\n\nlet main args = 0\n" ] with
    | Ok _ -> ()
    | Error e -> Assert.Fail $"expected it to compile: {e}"

[<Theory>]
[<InlineData("let f () = b\"x\"")>]
[<InlineData("let f (s: Slice<u8>) = s")>]
[<InlineData("let f (s: Slice<u8>) = Slice.clamp 1L 2L s")>]
[<InlineData("let rec f (s: Slice<u8>) : i64 =\n  Slice.length s = 0L then 0L\n  | f (Slice.clamp 1L (Slice.length s) s)")>]
[<InlineData("let f (s: Slice<u8>) (b: bool) =\n  let t = b then s | b\"x\"\n  t")>]
[<InlineData("let pick (s: Slice<u8>) = s\n\nlet f () = pick b\"x\"")>]
[<InlineData("let f (p: RawPtr<Slice<u8>>) = Furst.Unsafe.RawPtr.read p")>]
let ``Byte strings and slice parameters can be returned`` (source: string) = compiles source

[<Theory>]
[<InlineData("let f () = Slice.length (Slice.ofArray [1; 2])")>]
[<InlineData("let f () =\n  let xs = [1; 2]\n  let s = Slice.ofArray xs\n  xs")>]
[<InlineData("let count (s: Slice<i32>) = Slice.length s\n\nlet f () = count (Slice.ofArray [1; 2])")>]
[<InlineData("let f () = Furst.Unsafe.ptr (Slice.ofArray [1; 2])")>]
let ``What isn't a slice leaves freely`` (source: string) = compiles source

[<Theory>]
[<InlineData("let f () =\n  let s = Slice.ofArray [1uy]\n  let s = b\"x\"\n  s")>]
[<InlineData("let f (b: bool) =\n  let s = b\"x\"\n  b then (Slice.length (Slice.ofArray [1]) = 0L then s | s) | s")>]
let ``A later let with the same name is a new value`` (source: string) = compiles source

[<Theory>]
[<InlineData("let f () =\n  let h = Header { body = Slice.ofArray [1uy]; used = 3L }\n  h.used")>]
[<InlineData("let pick (n: i64) = b\"x\"\n\nlet f () =\n  let h = Header { body = Slice.ofArray [1uy]; used = 3L }\n  pick h.used")>]
[<InlineData("let f () =\n  let h = Header { body = Slice.ofArray [1uy]; used = 3L }\n  Header { body = b\"x\"; used = h.used }")>]
let ``A field that can't hold a slice isn't local`` (source: string) =
    compiles ("struct Header {\n  body: Slice<u8>\n  used: i64\n}\n\n" + source)

[<Theory>]
[<InlineData("let f () =\n  let m = Message { title = b\"x\"; body = Slice.ofArray [1uy] }\n  m.title")>]
[<InlineData("let f () =\n  let m = Message { title = b\"x\"; body = Slice.ofArray [1uy] }\n  let n = m\n  let t = n.title\n  Message { title = t; body = n.title }")>]
[<InlineData("let f () =\n  let p = Pair { first = Message { title = b\"x\"; body = Slice.ofArray [1uy] }; count = 1 }\n  p.first.title")>]
[<InlineData("let f (b: bool) =\n  let buf = [1uy]\n  let m = b then Message { title = b\"x\"; body = Slice.ofArray buf } | Message { title = b\"y\"; body = b\"z\" }\n  m.title")>]
let ``A field built from something that outlives the function can be returned`` (source: string) =
    compiles ("struct Message {\n  title: Slice<u8>\n  body: Slice<u8>\n}\n\nstruct Pair {\n  first: Message\n  count: i32\n}\n\n" + source)

[<Theory>]
[<InlineData("let f () =\n  let buf = [1uy]\n  let k = Kept { bytes = buf }\n  k")>]
[<InlineData("let f () =\n  let buf = [1uy]\n  let k = Kept { bytes = buf }\n  k.bytes")>]
let ``A struct that holds the array itself can be returned`` (source: string) =
    compiles ("struct Kept {\n  bytes: u8[1]\n}\n\n" + source)

[<Fact>]
let ``A self tail call can pass on a slice it was given`` () =
    compiles "let rec sum (s: Slice<i32>) (i: i64) (acc: i32) =\n  i = Slice.length s then acc\n  | sum s (i + 1L) (acc + Slice.itemOr 0 i s)\n\nlet f () = sum (Slice.ofArray [1; 2]) 0L 0"

[<Fact>]
let ``A self call that isn't a tail call can take a local slice`` () =
    compiles "let rec f (s: Slice<i32>) (n: i32) : i32 =\n  n = 0 then 0\n  | 1 + f (Slice.ofArray [n]) (n - 1)"

[<Fact>]
let ``A nested function can use a local slice around it`` () =
    compiles "let f () =\n  let s = Slice.ofArray [1; 2]\n  let inner () = Slice.length s\n  inner ()"
