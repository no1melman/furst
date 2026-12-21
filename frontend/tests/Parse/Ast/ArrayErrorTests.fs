module Furst.Tests.Parse.Ast.ArrayErrorTests

open Xunit
open TokenCombinators

let private errorIn (source: string) =
    match Lexer.tokenise "test.fu" source with
    | Error e -> e
    | Ok rows ->
        match RowParser.parseFile rows emptyState with
        | Ok _ -> failwith "Expected an error"
        | Error e -> e.Message

[<Theory>]
[<InlineData("i32[0]", "`[0]` isn't an array size; write a whole number above zero, e.g. `i32[4]`")>]
[<InlineData("i32[]", "`[]` isn't an array size")>]
[<InlineData("i32[-1]", "`[-1]` isn't an array size")>]
[<InlineData("i32[n]", "`[n]` isn't an array size")>]
[<InlineData("i32[99999999999999999999]", "isn't an array size")>]
[<InlineData("i32[4", "expected `]` after the array size")>]
let ``A bad array size is an error`` (annotation: string, message: string) =
    Assert.Contains(message, errorIn $"let f (a: {annotation}) = 1\n")

[<Theory>]
[<InlineData("[]", "an array needs at least one element")>]
[<InlineData("[;]", "an array needs at least one element")>]
[<InlineData("[1 2]", "Expected ';' or newline between array elements")>]
[<InlineData("[1, 2]", "test.fu:2:5: separate items with `;` or a newline, not `,`")>]
[<InlineData("[1; 2", "`[` at line 2, column 3 is never closed")>]
[<InlineData("[1; 2}", "unexpected character '}'")>]
[<InlineData("1]", "unexpected character ']'")>]
[<InlineData("P { a = 1", "`{` at line 2, column 5 is never closed")>]
let ``A malformed array is an error`` (literal: string, message: string) =
    Assert.Contains(message, errorIn $"let f x =\n  {literal}\n")

[<Theory>]
[<InlineData("xs[0]")>]
[<InlineData("(g xs)[0]")>]
[<InlineData("g xs[0]")>]
[<InlineData("[1; 2][0]")>]
let ``Brackets touching a value don't index it`` (expression: string) =
    Assert.Contains("`[ ]` doesn't index; use `Slice.itemOr fallback index slice`", errorIn $"let f xs =\n  {expression}\n")
