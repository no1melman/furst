module Furst.Tests.Parse.Ast.FieldSuffixErrorTests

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
let ``Field suffix separated from its parenthesis is an error`` () =
    let error = parseError """
let f p =
  (make 1 2) .x
"""
    Assert.Contains("FieldSuffix", error.Message)
