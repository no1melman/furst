module Furst.Tests.Parse.Ast.WildcardErrorTests

open Xunit
open TokenCombinators

let private parseError (source: string) =
    match Lexer.tokenise "test.fu" source with
    | Error e -> failwith $"Lex failed: {e}"
    | Ok rows ->
        match RowParser.parseFile rows emptyState with
        | Ok _ -> failwith "Expected a parse error"
        | Error e -> e

[<Fact>]
let ``Wildcard read as a value is an error`` () =
    let error = parseError """
let f _ =
  _ + 1
"""
    Assert.Equal("'_' is a wildcard and cannot be used as a value", error.Message)
