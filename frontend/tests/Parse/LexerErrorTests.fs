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
