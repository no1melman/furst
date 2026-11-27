module Furst.Tests.Parse.CoreExpressionLexerTests

open Xunit
open Types

let private tokensOf (source: string) =
    match Lexer.tokenise "test" source with
    | Ok (row :: _) -> row.Expressions |> List.map _.Token
    | Ok [] -> failwith "no rows"
    | Error e -> failwith $"lex failed: {e}"

let private lexError (source: string) =
    match Lexer.tokenise "test" source with
    | Ok rows -> failwith $"expected lex error, got {rows}"
    | Error e -> e

[<Fact>]
let ``true false and not are keywords`` () =
    Assert.Equal<Tokens list>([ BooleanLiteral true; BooleanLiteral false; NotKeyword ], tokensOf "true false not")

[<Fact>]
let ``Words starting with keywords stay names`` () =
    Assert.Equal<Tokens list>([ Name (Word "notable"); Name (Word "trueish") ], tokensOf "notable trueish")

[<Fact>]
let ``Operator symbols lex longest first`` () =
    let expected =
        [ LessLessLess; GreaterGreaterGreater; AmpAmpAmp; BarBarBar; HatHatHat; TildeTildeTilde
          AmpAmp; BarBar; LessGreater; LessEqual; GreaterEqual; LessThan; GreaterThan; Slash; Percent; Assignment ]
    Assert.Equal<Tokens list>(expected, tokensOf "<<< >>> &&& ||| ^^^ ~~~ && || <> <= >= < > / % =")

[<Fact>]
let ``Operators lex without surrounding spaces`` () =
    Assert.Equal<Tokens list>([ Name (Word "a"); LessEqual; Name (Word "b") ], tokensOf "a<=b")

[<Theory>]
[<InlineData("42", "i32")>]
[<InlineData("42y", "i8")>]
[<InlineData("42s", "i16")>]
[<InlineData("42L", "i64")>]
[<InlineData("42uy", "u8")>]
[<InlineData("42us", "u16")>]
[<InlineData("42u", "u32")>]
[<InlineData("42UL", "u64")>]
let ``Integer suffix selects type`` (source: string, expected: string) =
    match tokensOf source with
    | [ NumberLiteral (IntValue (value, kind)) ] ->
        Assert.Equal(42I, value)
        Assert.Equal(expected, typeName kind)
    | other -> Assert.Fail($"unexpected tokens {other}")

[<Fact>]
let ``Float literals default to double and f suffix gives float`` () =
    Assert.Equal<Tokens list>(
        [ NumberLiteral (FloatValue (3.14, Double)); NumberLiteral (FloatValue (2.5, Float)); NumberLiteral (FloatValue (1e3, Double)) ],
        tokensOf "3.14 2.5f 1e3")

[<Fact>]
let ``Hex binary and separators`` () =
    Assert.Equal<Tokens list>(
        [ NumberLiteral (IntValue (255I, I32)); NumberLiteral (IntValue (160I, U8)); NumberLiteral (IntValue (1000000I, I32)) ],
        tokensOf "0xFF 0b1010_0000uy 1_000_000")

[<Fact>]
let ``Hex literal denotes bit pattern of signed type`` () =
    Assert.Equal<Tokens list>([ NumberLiteral (IntValue (-1I, I8)); NumberLiteral (IntValue (-1I, I32)) ], tokensOf "0xFFy 0xFFFFFFFF")

[<Fact>]
let ``Invalid suffix is a lex error`` () =
    Assert.Contains("invalid numeric literal suffix 'zz'", lexError "42zz")

[<Fact>]
let ``Float suffix on integer is a lex error`` () =
    Assert.Contains("needs a decimal point", lexError "1f")

[<Fact>]
let ``Trailing separator is a lex error`` () =
    Assert.Contains("must be followed by a digit", lexError "1_")

[<Fact>]
let ``Char literals lex to scalar values`` () =
    Assert.Equal<Tokens list>(
        [ CharacterLiteral 97; CharacterLiteral 10; CharacterLiteral 9; CharacterLiteral 92; CharacterLiteral 39; CharacterLiteral 0 ],
        tokensOf """'a' '\n' '\t' '\\' '\'' '\0'""")

[<Fact>]
let ``Unicode escape and astral char literal`` () =
    Assert.Equal<Tokens list>([ CharacterLiteral 0x1F600; CharacterLiteral 0x1F600 ], tokensOf "'\\u{1F600}' '😀'")

[<Fact>]
let ``Surrogate code point is not a char`` () =
    Assert.Contains("not a Unicode scalar value", lexError "'\\u{D800}'")

[<Fact>]
let ``Code point above 10FFFF is not a char`` () =
    Assert.Contains("not a Unicode scalar value", lexError "'\\u{110000}'")

[<Fact>]
let ``Unterminated char literal is a lex error`` () =
    lexError "'ab'" |> ignore
