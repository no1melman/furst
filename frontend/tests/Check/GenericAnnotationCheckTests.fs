module Furst.Tests.Check.GenericAnnotationCheckTests

open Xunit
open Types
open TokenCombinators
open Lowered

let private lower (source: string) =
    match Lexer.tokenise "test.fu" source with
    | Error e -> failwith $"Lex failed: {e}"
    | Ok rows ->
        match RowParser.parseFile rows emptyState with
        | Error e -> Error e.Message
        | Ok (nodes, _) ->
            let ctx = { ProjectType = Executable; EntryPoint = Some Pipeline.EntryPointName; ModulePath = ModulePath [] }
            Pipeline.lower ctx nodes

let private lowerError source =
    match lower source with
    | Ok _ -> failwith "Expected an error"
    | Error e -> e

let private returnTypeOf name source =
    match lower source with
    | Error e -> failwith $"Expected success, got: {e}"
    | Ok defs -> defs |> List.pick (function TopFunction fn when fn.Name = name -> Some fn.ReturnType | _ -> None)

let private pointDecl = "struct Point {\n  x: i32\n}\n"

[<Fact>]
let ``Unknown generic type is an error`` () =
    Assert.Contains("unknown type 'List'", lowerError "let f (xs: List<i32>) =\n  1\n")

[<Fact>]
let ``Unknown type argument is an error after a known head`` () =
    Assert.Contains("unknown type 'Stirng'", lowerError (pointDecl + "let f (p: Point<Stirng>) =\n  1\n"))

[<Fact>]
let ``Applying a non-generic type is an error`` () =
    Assert.Contains("'Point' takes no type arguments", lowerError (pointDecl + "let f (p: Point<i32>) =\n  1\n"))

[<Fact>]
let ``Type parameter in a signature is not supported yet`` () =
    Assert.Contains("type parameter 'T': generic functions and structs aren't supported yet", lowerError "let f (x: T) =\n  x\n")

[<Fact>]
let ``Type parameter in a struct field is not supported yet`` () =
    Assert.Contains("type parameter 'TKey'", lowerError "struct Entry {\n  key: TKey\n}\n")

[<Fact>]
let ``Hole parameter is inferred`` () =
    Assert.Equal(I32, returnTypeOf "f" "let f (x: _) =\n  x + 1\n")

[<Fact>]
let ``Hole let binding is inferred`` () =
    Assert.Equal(Bool, returnTypeOf "f" "let f x =\n  let b : _ = x < 1\n  b\n")

[<Fact>]
let ``Hole struct field is an error`` () =
    Assert.Contains("field 'a' of struct 'Bag' needs a written type", lowerError "struct Bag {\n  a: _\n}\n")

[<Fact>]
let ``Explicit type parameters are not supported yet`` () =
    Assert.Contains("in 'pick': generic functions aren't supported yet (EPICS 8.3–8.4)", lowerError "let pick<T> (a: i32) =\n  a\n")

[<Fact>]
let ``Generic struct is not supported yet`` () =
    Assert.Contains("struct 'Pair': generic structs aren't supported yet (EPICS 8.7)", lowerError "struct Pair<A, B> {\n  first: A\n  second: B\n}\n")
