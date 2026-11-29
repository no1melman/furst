module Furst.Tests.Parse.Ast.FieldSuffixTests

open Xunit
open Ast
open TokenCombinators

let private bodyOf (source: string) =
    match Lexer.tokenise "test.fu" source with
    | Error e -> failwith $"Lex failed: {e}"
    | Ok rows ->
        match RowParser.parseFile rows emptyState with
        | Error e -> failwith $"Parse failed: {e.Message}"
        | Ok (nodes, _) ->
            match nodes |> List.last |> functionDetailsOf with
            | Some { Body = BodyExpression body } -> List.last body
            | _ -> failwith "Expected a function"

[<Fact>]
let ``Field of a parenthesised call`` () =
    let result = bodyOf """
let f p =
  (make 1 2).x
"""
    match result.Expr with
    | FieldAccessExpression { FieldName = "x"; Target = { Expr = FunctionCallExpression call } } ->
        Assert.Equal("make", call.FunctionName)
    | other -> Assert.Fail($"Expected field access on a call, got {other}")

[<Fact>]
let ``Chained fields of a parenthesised call`` () =
    let result = bodyOf """
let f p =
  (line 0).finish.y
"""
    match result.Expr with
    | FieldAccessExpression { FieldName = "y"; Target = { Expr = FieldAccessExpression { FieldName = "finish"; Target = { Expr = FunctionCallExpression _ } } } } -> ()
    | other -> Assert.Fail($"Expected chained field access, got {other}")

[<Fact>]
let ``Parenthesised field access is a function argument`` () =
    let result = bodyOf """
let f p =
  add (make 1 2).y 3
"""
    match result.Expr with
    | FunctionCallExpression { FunctionName = "add"; Arguments = [ { Expr = FieldAccessExpression { FieldName = "y" } }; _ ] } -> ()
    | other -> Assert.Fail($"Expected add applied to a field access, got {other}")
