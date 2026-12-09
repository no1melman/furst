module Furst.Tests.Parse.Ast.WildcardTests

open Xunit
open Types
open Ast
open TokenCombinators

let private parse (source: string) =
    match Lexer.tokenise "test.fu" source with
    | Error e -> failwith $"Lex failed: {e}"
    | Ok rows ->
        match RowParser.parseFile rows emptyState with
        | Error e -> failwith $"Parse failed: {e.Message}"
        | Ok (nodes, _) -> nodes

let private functionNamed name nodes =
    nodes |> List.pick (fun node ->
        match functionDetailsOf node with
        | Some details when details.Identifier = name -> Some details
        | _ -> None)

let private parameterNames (details: FunctionDetails) =
    details.Parameters |> List.map (fun p -> let (Word w) = p.Name in w)

[<Fact>]
let ``Wildcard parameter is ignored`` () =
    let source = """
let f _ x =
  x
"""
    let details = parse source |> functionNamed "f"
    Assert.Equal<string list>([ "_"; "x" ], parameterNames details)

[<Fact>]
let ``Several wildcard parameters in one function`` () =
    let source = """
let g _ _ =
  7
"""
    let details = parse source |> functionNamed "g"
    Assert.Equal<string list>([ "_"; "_" ], parameterNames details)

[<Fact>]
let ``Wildcard let binding discards its value`` () =
    let source = """
let main args =
  let _ = 1 + 2
  0
"""
    let details = parse source |> functionNamed "main"
    match details.Body with
    | BodyExpression (first :: _) ->
        match first.Expr with
        | LetBindingExpression binding -> Assert.Equal(Wildcard, binding.Name)
        | other -> Assert.Fail($"Expected a let binding, got {other}")
    | _ -> Assert.Fail("Expected a body")
