module Furst.Tests.Parse.Ast.ArrayTests

open Xunit
open Types
open Ast
open TokenCombinators

let private lastFunction (source: string) =
    match Lexer.tokenise "test.fu" source with
    | Error e -> failwith $"Lex failed: {e}"
    | Ok rows ->
        match RowParser.parseFile rows emptyState with
        | Error e -> failwith $"Parse failed: {e.Message}"
        | Ok (nodes, _) -> nodes |> List.last |> functionDetailsOf |> Option.defaultWith (fun () -> failwith "Expected a function")

let private lastExpression (source: string) =
    let (BodyExpression body) = (lastFunction source).Body
    List.last body

let private paramType (annotation: string) = (lastFunction $"let f (a: {annotation}) =\n  1\n").Parameters.Head.Type

let private ints (node: ExpressionNode) =
    match node.Expr with
    | ArrayExpression elements ->
        elements |> List.map (fun element -> match element.Expr with LiteralExpression (IntLiteral i) -> i | other -> failwith $"not an int: {other}")
    | other -> failwith $"not an array: {other}"

[<Theory>]
[<InlineData("[1; 2; 3]")>]
[<InlineData("[1; 2; 3;]")>]
[<InlineData("[ 1;2 ;3 ]")>]
[<InlineData("[1; 2\n   3]")>]
[<InlineData("[\n    1\n    2\n    3\n  ]")>]
[<InlineData("[\n    1;\n\n    2;\n    3\n  ]")>]
let ``Elements are separated by semicolons or newlines`` (literal: string) =
    Assert.Equal<int list>([ 1; 2; 3 ], ints (lastExpression $"let f x =\n  {literal}\n"))

[<Fact>]
let ``Elements are whole expressions`` () =
    match (lastExpression "let f x =\n  [g x; x + 1; x > 0 then 1 | 2]\n").Expr with
    | ArrayExpression [ { Expr = FunctionCallExpression _ }; { Expr = OperatorExpression _ }; { Expr = IfExpression _ } ] -> ()
    | other -> Assert.Fail $"unexpected {other}"

[<Fact>]
let ``Arrays hold arrays and structs`` () =
    match (lastExpression "let f x =\n  [[1; 2]; [3; 4]]\n").Expr with
    | ArrayExpression [ first; second ] -> Assert.Equal<int list>([ 1; 2; 3; 4 ], ints first @ ints second)
    | other -> Assert.Fail $"unexpected {other}"
    match (lastExpression "let f x =\n  [P { a = 1; b = 2 }; P { a = [3]; b = 4 }]\n").Expr with
    | ArrayExpression [ { Expr = StructConstructExpression _ }; { Expr = StructConstructExpression _ } ] -> ()
    | other -> Assert.Fail $"unexpected {other}"

[<Fact>]
let ``An array after a space is an argument`` () =
    match (lastExpression "let f x =\n  g [1; 2] x\n").Expr with
    | FunctionCallExpression { FunctionName = "g"; Arguments = [ { Expr = ArrayExpression _ }; { Expr = IdentifierExpression "x" } ] } -> ()
    | other -> Assert.Fail $"unexpected {other}"

[<Fact>]
let ``The location covers the brackets`` () =
    let location = (lastExpression "let f x =\n  [1; 2]\n").Location
    Assert.Equal((Column 3L, Column 9L), (location.StartCol, location.EndCol))

[<Fact>]
let ``A size after a type makes an array type`` () =
    Assert.Equal(FixedArray (I32, 4L), paramType "i32[4]")
    Assert.Equal(FixedArray (UserDefined "Geo.Point", 2L), paramType "Geo.Point[2]")
    Assert.Equal(FixedArray (sliceOf U8, 2L), paramType "Slice<u8>[2]")
    Assert.Equal(sliceOf (FixedArray (U8, 2L)), paramType "Slice<u8[2]>")

[<Fact>]
let ``The last size is the outermost array`` () =
    Assert.Equal(FixedArray (FixedArray (I32, 2L), 3L), paramType "i32[2][3]")
    Assert.Equal("i32[2][3]", typeName (paramType "i32[2][3]"))
