module Furst.Tests.Check.ExternErrorTests

open Xunit
open Furst.Tests.CompileHelper

let private errorOf (result: Result<'a, string>) =
    match result with
    | Ok _ -> failwith "expected a compile error"
    | Error e -> e

let private unsafeError files = compileUnsafeSource files |> errorOf

[<Theory>]
[<InlineData("extern f (s: string) : i32", "string")>]
[<InlineData("extern f (c: char) : i32", "char")>]
[<InlineData("extern f () : string", "string")>]
[<InlineData("extern f (x: T) : i32", "T")>]
[<InlineData("extern f (p: RawPtr<_>) : i32", "RawPtr<_>")>]
[<InlineData("struct Point {\n  x: i32\n}\n\nextern f (p: Point) : i32", "Point")>]
let ``A type C can't take is an error`` (declaration: string, typeName: string) =
    let error = unsafeError [ "main.fu", $"{declaration}\n\nlet main args = 0\n" ]
    Assert.Contains($"'f': `{typeName}` can't cross into C; use an integer type, `float`, `double`, `bool` or a `RawPtr` to one of them", error)

[<Fact>]
let ``Unit next to other parameters is an error`` () =
    let error = unsafeError [ "main.fu", "extern f () (x: i32) : i32\n\nlet main args = 0\n" ]
    Assert.Contains("'f': `()` must be the only parameter of an `extern`", error)

[<Theory>]
[<InlineData("extern getpid () : i32\n\nlet main args = 0\n", "line 1, column 1")>]
[<InlineData("mod Posix\n  extern getpid () : i32\n\nlet main args = 0\n", "line 2, column 3")>]
let ``Extern without unsafe is an error`` (source: string, place: string) =
    let error = compileSource [ "main.fu", source ] |> errorOf
    Assert.Contains($"`extern` 'getpid' at {place} needs a project with `unsafe: true` in its furst.yaml", error)

[<Fact>]
let ``Private extern can't be called from another module`` () =
    let error = unsafeError [ "posix.fu", "private extern abs (n: i32) : i32\n"; "main.fu", "let main args = Posix.abs 1\n" ]
    Assert.Contains("Posix.abs", error)

[<Fact>]
let ``Argument types are checked against the extern`` () =
    let error = unsafeError [ "main.fu", "extern abs (n: i32) : i32\n\nlet main args = abs true\n" ]
    Assert.Contains("type error", error)

[<Fact>]
let ``A top-level value can't call an extern`` () =
    let error = unsafeError [ "main.fu", "extern getpid () : i32\n\nlet pid = getpid ()\n\nlet main args = 0\n" ]
    Assert.Contains("top-level value 'pid' must be a constant", error)

[<Fact>]
let ``An extern and a function can't share a name`` () =
    let error = unsafeError [ "main.fu", "extern abs (n: i32) : i32\n\nlet abs x = x + 1\n\nlet main args = 0\n" ]
    Assert.Contains("duplicate symbol: Main.abs", error)

[<Fact>]
let ``Declaring one C function with different types is an error`` () =
    let error =
        unsafeError [
            "a.fu", "extern \"read\" aRead (fd: i32) : i64\n"
            "b.fu", "extern \"read\" bRead (fd: i32) : i32\n"
            "main.fu", "let main args = 0\n"
        ]
    Assert.Equal("'A.aRead' and 'B.bRead' declare the C function `read` with different types", error)
