module Furst.Tests.Parse.KeywordLexerTests

open Xunit
open Types

let private rowsOf (source: string) =
    match Lexer.tokenise "test" source with
    | Ok rows -> rows
    | Error e -> failwith $"lex failed: {e}"

let private tokensOf (source: string) =
    match rowsOf source with
    | row :: _ -> row.Expressions |> List.map _.Token
    | [] -> failwith "no rows"

[<Theory>]
[<InlineData("letter")>]
[<InlineData("model")>]
[<InlineData("openFile")>]
[<InlineData("library")>]
[<InlineData("privateKey")>]
[<InlineData("structure")>]
[<InlineData("matches")>]
[<InlineData("typeName")>]
[<InlineData("trueish")>]
[<InlineData("falsehood")>]
[<InlineData("notable")>]
[<InlineData("iffy")>]
[<InlineData("thenable")>]
[<InlineData("elsewhere")>]
[<InlineData("elifant")>]
[<InlineData("recurse")>]
[<InlineData("android")>]
[<InlineData("funny")>]
[<InlineData("let2")>]
let ``Identifier starting with a keyword lexes as one name`` (word: string) =
    Assert.Equal<Tokens list>([ Name (Word word) ], tokensOf word)

[<Theory>]
[<InlineData("letter")>]
[<InlineData("model")>]
[<InlineData("openFile")>]
[<InlineData("library")>]
[<InlineData("privateKey")>]
[<InlineData("structure")>]
[<InlineData("matches")>]
[<InlineData("typeName")>]
[<InlineData("iffy")>]
[<InlineData("recurse")>]
[<InlineData("android")>]
let ``Identifier starting with a keyword can be bound`` (word: string) =
    match tokensOf $"let {word} = 1" with
    | [ Let; Name (Word name); Assignment; NumberLiteral _ ] -> Assert.Equal(word, name)
    | other -> Assert.Fail($"unexpected tokens {other}")

[<Theory>]
[<InlineData("letter")>]
[<InlineData("model")>]
[<InlineData("structure")>]
[<InlineData("iffy")>]
let ``Identifier starting with a keyword can start an expression row`` (word: string) =
    match tokensOf $"{word} + 1" with
    | [ Name (Word name); Addition; NumberLiteral _ ] -> Assert.Equal(word, name)
    | other -> Assert.Fail($"unexpected tokens {other}")

[<Fact>]
let ``Declaration keywords still lex as keywords`` () =
    Assert.Equal<Tokens list>([ Mod; Name (Word "Geometry") ], tokensOf "mod Geometry")
    Assert.Equal<Tokens list>([ Open; Name (Word "Geometry") ], tokensOf "open Geometry")
    Assert.Equal<Tokens list>([ Lib; Name (Word "Shapes") ], tokensOf "lib Shapes")
    Assert.Equal<Tokens list>([ Match; Type ], tokensOf "match type")

[<Fact>]
let ``Control flow keywords lex as keywords`` () =
    Assert.Equal<Tokens list>(
        [ IfKeyword; Name (Word "a"); ThenKeyword; Name (Word "b"); ElifKeyword; Name (Word "c")
          ThenKeyword; Name (Word "d"); ElseKeyword; Name (Word "e") ],
        tokensOf "if a then b elif c then d else e")

[<Fact>]
let ``let rec lexes rec before the name`` () =
    match tokensOf "let rec loop n = n" with
    | [ Let; RecKeyword; Name (Word "loop"); Parameter "n"; Assignment; Name (Word "n") ] -> ()
    | other -> Assert.Fail($"unexpected tokens {other}")

[<Fact>]
let ``let with a name starting with rec is not recursive`` () =
    match tokensOf "let recurse n = n" with
    | [ Let; Name (Word "recurse"); Parameter "n"; Assignment; Name (Word "n") ] -> ()
    | other -> Assert.Fail($"unexpected tokens {other}")

[<Fact>]
let ``and lexes like a let header`` () =
    match tokensOf "and isOdd n = n" with
    | [ AndKeyword; Name (Word "isOdd"); Parameter "n"; Assignment; Name (Word "n") ] -> ()
    | other -> Assert.Fail($"unexpected tokens {other}")

[<Fact>]
let ``Private let with a keyword-prefixed name`` () =
    match tokensOf "private let letter = 1" with
    | [ Private; Let; Name (Word "letter"); Assignment; NumberLiteral _ ] -> ()
    | other -> Assert.Fail($"unexpected tokens {other}")

[<Fact>]
let ``Struct named with a keyword prefix`` () =
    match tokensOf "struct structure { x: i32 }" with
    | [ Struct; Name (Word "structure"); OpenBrace; Name (Word "x"); TypeIdentifier; TypeDefinition I32; ClosedBrace ] -> ()
    | other -> Assert.Fail($"unexpected tokens {other}")

[<Fact>]
let ``Unit type name lexes as a type`` () =
    match tokensOf "let f (x: unit) = x" with
    | [ Let; Name (Word "f"); OpenParen; Parameter "x"; TypeIdentifier; TypeDefinition Unit; ClosedParen; Assignment; Name (Word "x") ] -> ()
    | other -> Assert.Fail($"unexpected tokens {other}")

[<Fact>]
let ``Rows nest by relative indentation`` () =
    let source = "let f x =\n    let y = x\n    let g a =\n        1\n    let h b =\n        2\n"
    match rowsOf source with
    | [ fn ] ->
        Assert.Equal(3, fn.Body.Length)
        Assert.Equal(1, fn.Body.[1].Body.Length)
        Assert.Equal(1, fn.Body.[2].Body.Length)
    | other -> Assert.Fail($"unexpected rows {other}")
