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
