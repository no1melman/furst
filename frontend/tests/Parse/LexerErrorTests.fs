module Furst.Tests.Parse.LexerErrorTests

open Xunit

let private lexError (source: string) =
    match Lexer.tokenise "test.fu" source with
    | Ok _ -> failwith "Expected a lex error"
    | Error e -> e

[<Fact>]
let ``Unknown character is an error at its position, not a truncated file`` () =
    let error = lexError """
let f x =
  x $ 1

let main args =
  f 2
"""
    Assert.Equal("test.fu:3:5: unexpected character '$'", error)

[<Fact>]
let ``Unknown character on the last line is an error`` () =
    let error = lexError """
let main args =
  0 #"""
    Assert.Equal("test.fu:3:5: unexpected character '#'", error)

[<Fact>]
let ``Underscore inside a let name is an error with the camelCase fix`` () =
    let error = lexError """
let my_value = 1
"""
    Assert.Equal("test.fu:2:5: identifiers can't contain '_'; write `myValue`", error)

[<Fact>]
let ``Leading underscore on a parameter is an error`` () =
    let error = lexError """
let f _x =
  1
"""
    Assert.Equal("test.fu:2:7: identifiers can't contain '_'; write `x`", error)

[<Fact>]
let ``Trailing underscore on a parameter is an error, not a wildcard`` () =
    let error = lexError """
let f x_ =
  1
"""
    Assert.Equal("test.fu:2:7: identifiers can't contain '_'; write `x`", error)

[<Fact>]
let ``Underscore inside a type annotation is an error`` () =
    let error = lexError """
let f (p: my_type) =
  1
"""
    Assert.Equal("test.fu:2:11: identifiers can't contain '_'; write `myType`", error)

[<Fact>]
let ``Underscore inside a qualified name is an error at the name`` () =
    let error = lexError """
let main args =
  Utils.do_it 1
"""
    Assert.Equal("test.fu:3:3: identifiers can't contain '_'; write `doIt`", error)

[<Fact>]
let ``Underscore inside a struct field name is an error`` () =
    let error = lexError """
struct Point {
  x_pos: i32
}
"""
    Assert.Equal("test.fu:3:3: identifiers can't contain '_'; write `xPos`", error)

let private lexOk (source: string) =
    match Lexer.tokenise "test.fu" source with
    | Ok rows -> rows
    | Error e -> failwith e

[<Fact>]
let ``A comment between code lines lexes like a blank line`` () =
    let withComment = lexOk """
let f x =
  // note
  x
"""
    let withBlank = lexOk """
let f x =

  x
"""
    Assert.Equal<Types.Row list>(withBlank, withComment)

[<Fact>]
let ``A comment at any indent does not change nesting`` () =
    let rows = lexOk """
let f x =
  let y = x
// note
  y

let main args =
  f 1
"""
    Assert.Equal(2, rows.Length)
    Assert.Equal(2, rows.Head.Body.Length)

[<Fact>]
let ``A trailing comment is an undefined slash-slash operator`` () =
    let error = lexError """
let x = 1 // note
"""
    Assert.Equal("test.fu:2:11: `//` isn't defined as an operator; comments go on their own line", error)

[<Fact>]
let ``A defined slash-slash operator lexes as an operator use`` () =
    let rows = lexOk """
let (//) a b = a + b

let main args =
  1 // 2
"""
    let usesOperator =
        rows.[1].Body.Head.Expressions
        |> List.exists (fun token -> match token.Token with Types.OperatorUse _ -> true | _ -> false)
    Assert.True(usesOperator)

[<Fact>]
let ``Consecutive comments are an error`` () =
    let error = lexError """
let a = 1
// one
// two
let b = 2
"""
    Assert.Equal("test.fu:3:1: comments can't be next to each other; write one line", error)

[<Fact>]
let ``Comments separated only by a blank line are an error`` () =
    let error = lexError """
let a = 1
// one

// two
let b = 2
"""
    Assert.Equal("test.fu:3:1: comments can't be next to each other; write one line", error)

[<Fact>]
let ``A comment with no code above it is an error`` () =
    let error = lexError """
// top
let a = 1
"""
    Assert.Equal("test.fu:2:1: a comment needs code above and below it", error)

[<Fact>]
let ``A comment with no code below it is an error`` () =
    let error = lexError """
let a = 1
// end
"""
    Assert.Equal("test.fu:3:1: a comment needs code above and below it", error)

[<Fact>]
let ``Triple slash is reserved`` () =
    let error = lexError """
let f x =
  /// doc
  x
"""
    Assert.Equal("test.fu:3:3: `///` is reserved for documentation", error)
