module Furst.Tests.Parse.Ast.UnitParameterTests

open Xunit
open Types
open Ast
open TokenCombinators

let private functionOf (source: string) =
    match Lexer.tokenise "test.fu" source with
    | Error e -> failwith $"Lex failed: {e}"
    | Ok rows ->
        match RowParser.parseFile rows emptyState with
        | Error e -> failwith $"Parse failed: {e.Message}"
        | Ok (nodes, _) ->
            match nodes |> List.last |> functionDetailsOf with
            | Some details -> details
            | None -> failwith "Expected a function"

let private parameters (details: FunctionDetails) =
    details.Parameters |> List.map (fun p -> let (Word w) = p.Name in w, p.Type)

[<Fact>]
let ``Unit parameter is a unit-typed wildcard`` () =
    let details = functionOf """
let seven () =
  7
"""
    Assert.Equal<(string * TypeDefinitions) list>([ "_", Unit ], parameters details)

[<Fact>]
let ``Unit parameter after a named parameter`` () =
    let details = functionOf """
let f x () =
  x
"""
    Assert.Equal<(string * TypeDefinitions) list>([ "x", Inferred; "_", Unit ], parameters details)
