module Furst.Tests.Parse.ByteStringLexerTests

open Xunit
open Types

let private rowTokens (source: string) =
    match Lexer.tokenise "test" source with
    | Ok (row :: _) -> row.Expressions
    | Ok [] -> failwith "no rows"
    | Error e -> failwith $"lex failed: {e}"

let private tokensOf = rowTokens >> List.map _.Token

let private lexError (source: string) =
    match Lexer.tokenise "test" source with
    | Ok rows -> failwith $"expected lex error, got {rows}"
    | Error e -> e

[<Fact>]
let ``Plain characters become their ASCII bytes`` () =
    Assert.Equal<Tokens list>([ ByteStringLiteral [| 104uy; 105uy; 33uy |] ], tokensOf "b\"hi!\"")

[<Fact>]
let ``An empty byte string has no bytes`` () =
    Assert.Equal<Tokens list>([ ByteStringLiteral [||] ], tokensOf "b\"\"")

[<Fact>]
let ``Every escape is one byte`` () =
    Assert.Equal<Tokens list>(
        [ ByteStringLiteral [| 10uy; 13uy; 9uy; 92uy; 34uy; 0uy; 0xC3uy; 0xa9uy |] ],
        tokensOf """b"\n\r\t\\\"\0\xC3\xa9" """)

[<Fact>]
let ``Two slashes inside a byte string aren't a comment`` () =
    Assert.Equal<Tokens list>([ ByteStringLiteral "http://a"B ], tokensOf "b\"http://a\"")

[<Fact>]
let ``The token length covers the source text, not the bytes`` () =
    let token = rowTokens """let x = b"\x00\n" """ |> List.last
    Assert.Equal((Column 9L, TokenLength 9), (token.Column, token.Length))

[<Fact>]
let ``b on its own stays a name`` () =
    Assert.Equal<Tokens list>([ Name (Word "b"); Addition; Name (Word "bytes") ], tokensOf "b + bytes")

[<Fact>]
let ``A non-ASCII character is an error that gives its bytes`` () =
    Assert.Contains("`é` isn't ASCII; in a byte string write its bytes: `\\xC3\\xA9`", lexError "b\"é\"")

[<Fact>]
let ``A character outside the basic plane is reported whole`` () =
    Assert.Contains("`😀` isn't ASCII; in a byte string write its bytes: `\\xF0\\x9F\\x98\\x80`", lexError "b\"😀\"")

[<Fact>]
let ``An unknown escape is an error`` () =
    Assert.Contains("unknown escape `\\q` in a byte string", lexError "b\"\\q\"")

[<Fact>]
let ``A hex escape needs two digits`` () =
    Assert.Contains("two hex digits", lexError "b\"\\x1\"")

[<Fact>]
let ``A byte string ends on its own line`` () =
    Assert.Contains("this byte string isn't closed", lexError "let x = b\"abc\nlet y = 1")
