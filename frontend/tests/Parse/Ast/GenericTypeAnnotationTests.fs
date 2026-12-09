module Furst.Tests.Parse.Ast.GenericTypeAnnotationTests

open Xunit
open Types
open Ast
open TokenCombinators

let private nodesOf (source: string) =
    match Lexer.tokenise "test.fu" source with
    | Error e -> failwith $"Lex failed: {e}"
    | Ok rows ->
        match RowParser.parseFile rows emptyState with
        | Error e -> failwith $"Parse failed: {e.Message}"
        | Ok (nodes, _) -> nodes

let private functionOf (source: string) =
    match nodesOf source |> List.last |> functionDetailsOf with
    | Some details -> details
    | None -> failwith "Expected a function"

let private paramTypes (source: string) =
    (functionOf source).Parameters |> List.map (fun p -> p.Type)

let private lexError (source: string) =
    match Lexer.tokenise "test.fu" source with
    | Ok _ -> failwith "Expected a lex error"
    | Error e -> e

let private list arg = Applied (UserDefined "List", [ arg ])

[<Fact>]
let ``Generic parameter type is an application`` () =
    Assert.Equal<TypeDefinitions list>([ list I32 ], paramTypes "let f (xs: List<i32>) =\n  1\n")

[<Fact>]
let ``Several type arguments`` () =
    Assert.Equal<TypeDefinitions list>(
        [ Applied (UserDefined "Result", [ TypeParam "E"; I32 ]) ],
        paramTypes "let f (r: Result<E, i32>) =\n  1\n")

[<Fact>]
let ``Nested application closes with >>`` () =
    Assert.Equal<TypeDefinitions list>(
        [ Applied (UserDefined "Pair", [ TypeParam "A"; list (TypeParam "B") ]) ],
        paramTypes "let f (p: Pair<A, List<B>>) =\n  1\n")

[<Fact>]
let ``Spaces inside the brackets are optional`` () =
    Assert.Equal<TypeDefinitions list>(
        [ Applied (UserDefined "Pair", [ I32; Bool ]) ],
        paramTypes "let f (p: Pair< i32 ,bool >) =\n  1\n")

[<Fact>]
let ``Qualified head keeps the dotted name`` () =
    Assert.Equal<TypeDefinitions list>(
        [ Applied (UserDefined "Geo.Pair", [ I32; I32 ]) ],
        paramTypes "let f (p: Geo.Pair<i32, i32>) =\n  1\n")

[<Fact>]
let ``Type parameter names follow ADR-0010.1p`` () =
    Assert.Equal<TypeDefinitions list>(
        [ TypeParam "T"; TypeParam "TKey"; TypeParam "T1"; UserDefined "Tree"; UserDefined "Tls" ],
        paramTypes "let f (a: T) (b: TKey) (c: T1) (d: Tree) (e: Tls) =\n  1\n")

[<Fact>]
let ``Underscore is a type hole`` () =
    Assert.Equal<TypeDefinitions list>([ Inferred; list Inferred ], paramTypes "let f (a: _) (xs: List<_>) =\n  1\n")

[<Fact>]
let ``Generic return type`` () =
    Assert.Equal(list I32, (functionOf "let f x : List<i32> =\n  x\n").Type)

[<Fact>]
let ``Generic local let type`` () =
    let details = functionOf "let f x =\n  let ys : List<_> = x\n  ys\n"
    let (BodyExpression body) = details.Body
    match body.Head.Expr with
    | LetBindingExpression letBinding -> Assert.Equal(list Inferred, letBinding.Type)
    | other -> failwith $"Expected a let binding, got {other}"

[<Fact>]
let ``Generic struct field type`` () =
    match (nodesOf "struct Bag {\n  items: List<i32>\n}\n").Head.Expr with
    | StructExpression structDef -> Assert.Equal<(string * TypeDefinitions) list>([ "items", list I32 ], structDef.Fields)
    | other -> failwith $"Expected a struct, got {other}"

[<Fact>]
let ``Comparison in a body is not a type`` () =
    let details = functionOf "let f (a: i32) (b: i32) : bool =\n  a < b\n"
    Assert.Equal(Bool, details.Type)

[<Fact>]
let ``Empty type argument list is an error with the hole hint`` () =
    Assert.Equal("test.fu:1:12: a type argument can't be empty; use `_` to infer it, e.g. `List<_>`", lexError "let f (xs: List<>) =\n  1\n")

[<Fact>]
let ``Unclosed type argument list is an error`` () =
    Assert.Equal("test.fu:1:12: expected `,` or `>` in the type argument list", lexError "let f (xs: List<i32) =\n  1\n")

[<Fact>]
let ``Underscore inside a type argument name is an error`` () =
    Assert.Contains("identifiers can't contain '_'; write `myType`", lexError "let f (xs: List<my_type>) =\n  1\n")

[<Fact>]
let ``Explicit type parameters after a function name`` () =
    let details = functionOf "let pick<T, TKey> (a: T) (k: TKey) =\n  a\n"
    Assert.Equal<string list>([ "T"; "TKey" ], details.TypeParams)
    Assert.Equal<TypeDefinitions list>([ TypeParam "T"; TypeParam "TKey" ], details.Parameters |> List.map (fun p -> p.Type))

[<Fact>]
let ``Function without a type parameter list has none`` () =
    Assert.Empty((functionOf "let f (a: i32) =\n  a\n").TypeParams)

[<Fact>]
let ``Explicit type parameters on a struct`` () =
    match (nodesOf "struct Pair<A, B> {\n  first: A\n  second: B\n}\n").Head.Expr with
    | StructExpression structDef ->
        Assert.Equal("Pair", structDef.Name)
        Assert.Equal<string list>([ "A"; "B" ], structDef.TypeParams)
    | other -> failwith $"Expected a struct, got {other}"

[<Fact>]
let ``Type parameter list takes only parameter-shaped names`` () =
    Assert.Contains("`Foo` isn't a type-parameter name", lexError "let f<Foo> (a: i32) =\n  a\n")

[<Fact>]
let ``Type parameter declared twice is an error`` () =
    Assert.Contains("type parameter `T` is declared twice", lexError "let f<T, T> (a: T) =\n  a\n")

[<Fact>]
let ``Empty type parameter list is an error`` () =
    Assert.Contains("a type parameter list can't be empty", lexError "let f<> (a: i32) =\n  a\n")

[<Fact>]
let ``Struct can't have a type-parameter name`` () =
    match Lexer.tokenise "test.fu" "struct TKey {\n  a: i32\n}\n" with
    | Error e -> failwith $"Lex failed: {e}"
    | Ok rows ->
        match RowParser.parseFile rows emptyState with
        | Ok _ -> failwith "Expected a parse error"
        | Error e -> Assert.Equal("`TKey` is a type-parameter name and can't name a struct (ADR-0010.1p)", e.Message)

[<Fact>]
let ``Type parameters on a value are an error`` () =
    match Lexer.tokenise "test.fu" "let f x =\n  let y<T> = x\n  y\n" with
    | Error e -> failwith $"Lex failed: {e}"
    | Ok rows ->
        match RowParser.parseFile rows emptyState with
        | Ok _ -> failwith "Expected a parse error"
        | Error e -> Assert.Contains("'y' is not a function; only functions can have type parameters", e.Message)
