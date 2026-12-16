module Furst.Tests.Check.ArrayErrorTests

open Xunit
open Furst.Tests.CompileHelper

let private errorIn (source: string) =
    match compileUnsafeSource [ "main.fu", $"{source}\n\nlet main args = 0\n" ] with
    | Ok _ -> failwith "expected a compile error"
    | Error e -> e

[<Theory>]
[<InlineData("let f () = [1; true]", "array elements must have the same type, got i32 and bool at line 1, column 16")>]
[<InlineData("let f () = [[1]; [1; 2]]", "array elements must have the same type, got i32[1] and i32[2]")>]
[<InlineData("let f () : i32[2] = [1; 2; 3]", "annotated as i32[2] but has type i32[3]")>]
[<InlineData("let g (xs: i32[2]) = 0\n\nlet f () = g [1; 2; 3]", "i32[3]")>]
[<InlineData("let f (b: bool) = b then [1] | [1; 2]", "branches must have the same type, got i32[1] and i32[2]")>]
let ``Length and element type must match`` (source: string, message: string) =
    Assert.Contains(message, errorIn source)

[<Theory>]
[<InlineData("let f () = [(); ()]")>]
[<InlineData("let f (xs: unit[2]) = 0")>]
[<InlineData("let f () =\n  let g x = [x]\n  ignore (g ())\n  0")>]
let ``An array can't hold unit`` (source: string) =
    Assert.Contains("`unit` has no size, so an array can't hold it", errorIn source)

[<Theory>]
[<InlineData("let f () = [1] = [1]", "needs a number, char or bool, got i32[1]")>]
[<InlineData("let f () = [1] + [1]", "needs a numeric type, got i32[1]")>]
[<InlineData("let f (xs: i32[2]) = xs.length", "cannot access field 'length' on non-struct type i32[2]")>]
[<InlineData("let f (xs: i32[2]) = Slice.length xs", "i32[2]")>]
let ``An array is neither a number, a struct nor a slice`` (source: string, message: string) =
    Assert.Contains(message, errorIn source)

[<Theory>]
[<InlineData("struct Node {\n  next: Node[2]\n}", "struct 'Node' cannot contain itself by value")>]
[<InlineData("struct Row {\n  cells: _[2]\n}", "needs a written type")>]
[<InlineData("let f (xs: Missing[2]) = 0", "unknown type 'Missing'")>]
[<InlineData("extern sum (xs: i32[2]) : i32", "'sum': `i32[2]` can't cross into C")>]
let ``An array type must be usable where it's written`` (source: string, message: string) =
    Assert.Contains(message, errorIn source)

[<Theory>]
[<InlineData("let f () =\n  let xs = Array.fill 0\n  0", "line 2, column 12")>]
[<InlineData("let f (n: i32) = Array.fill n", "line 1, column 18")>]
[<InlineData("let f () =\n  ignore (Array.fill 0)\n  0", "line 2, column 10")>]
let ``Array.fill with no size to infer asks for one`` (source: string, location: string) =
    Assert.Contains($"nothing says how long this array is; annotate it, e.g. `u8[4096]` at {location}", errorIn source)

[<Theory>]
[<InlineData("let f () : u8[4] = Array.fill 0", "annotated as u8[4] but has type i32[_]")>]
[<InlineData("let f () : i32 = Array.fill 0", "annotated as i32 but has type i32[_]")>]
[<InlineData("let g (xs: i32[3]) = 0\n\nlet f () = g (Array.fill true)", "expected i32[3], got bool[_]")>]
[<InlineData("let f () =\n  let xs : _[4] = Array.fill ()\n  0", "`unit` has no size, so an array can't hold it")>]
[<InlineData("let zeros : u8[4] = Array.fill 0uy", "top-level value 'zeros' must be a constant")>]
let ``A misused Array.fill is an error`` (source: string, message: string) =
    Assert.Contains(message, errorIn source)

[<Fact>]
let ``A call inside a top-level array is an error`` () =
    Assert.Contains("top-level value 'xs' must be a constant", errorIn "let f a = a + 1\n\nlet xs = [1; f 1]")
