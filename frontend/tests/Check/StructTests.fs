module Furst.Tests.StructTests

open System.IO
open Xunit
open Types
open Ast
open TokenCombinators
open Lowered
open Furst.Tests.CompileHelper

let private parse (source: string) =
    match Lexer.tokenise "test.fu" source with
    | Error e -> failwith $"Parse error: {e}"
    | Ok rows ->
        match RowParser.parseFile rows emptyState with
        | Error e -> Error e.Message
        | Ok (nodes, _) -> Ok nodes

let private lower (source: string) =
    match parse source with
    | Error e -> Error e
    | Ok nodes ->
        let ctx = { ProjectType = Executable; EntryPoint = Some Pipeline.EntryPointName; ModulePath = ModulePath [] }
        Pipeline.lower ctx nodes

let private lowerOk source =
    match lower source with
    | Ok defs -> defs
    | Error e -> failwith $"Expected success, got: {e}"

let private lowerError source =
    match lower source with
    | Ok _ -> failwith "Expected a type error"
    | Error e -> e

let private findFunction name defs =
    defs |> List.pick (function TopFunction fn when fn.Name = name -> Some fn | _ -> None)

let private pointDecl = """
struct Point {
  x: i32
  y: i32
}
"""


// -- Parsing --

[<Fact>]
let ``Construction with semicolons parses to StructConstructExpression`` () =
    match parse "let p = Point { x = 1; y = 2 + 3 }" with
    | Ok [ { Expr = LetBindingExpression { Value = { Expr = StructConstructExpression construct } } } ] ->
        Assert.Equal("Point", construct.TypeName)
        Assert.Equal<string list>([ "x"; "y" ], construct.Fields |> List.map fst)
        match (snd construct.Fields.[1]).Expr with
        | OperatorExpression _ -> ()
        | other -> Assert.Fail($"Expected operator value, got {other}")
    | other -> Assert.Fail($"Unexpected parse: {other}")

[<Fact>]
let ``Construction with one field per line parses like semicolons`` () =
    let source = """
let p = Point {
  x = 1
  y = 2
}
"""
    match parse source with
    | Ok [ { Expr = LetBindingExpression { Value = { Expr = StructConstructExpression construct } } } ] ->
        Assert.Equal<string list>([ "x"; "y" ], construct.Fields |> List.map fst)
    | other -> Assert.Fail($"Unexpected parse: {other}")

[<Fact>]
let ``Nested construction parses`` () =
    match parse "let s = Segment { start = Point { x = 1; y = 2 }; finish = Point { x = 3; y = 4 } }" with
    | Ok [ { Expr = LetBindingExpression { Value = { Expr = StructConstructExpression construct } } } ] ->
        match construct.Fields with
        | [ ("start", { Expr = StructConstructExpression inner }); ("finish", { Expr = StructConstructExpression _ }) ] ->
            Assert.Equal("Point", inner.TypeName)
        | other -> Assert.Fail($"Unexpected fields: {other}")
    | other -> Assert.Fail($"Unexpected parse: {other}")

[<Fact>]
let ``Fields on one line without separator is a parse error`` () =
    match parse "let p = Point { x = 1 y = 2 }" with
    | Error msg -> Assert.Contains("Expected ';' or newline between fields", msg)
    | Ok _ -> Assert.Fail("Expected parse error")

[<Fact>]
let ``Return type annotation is parsed`` () =
    match parse "let f (a: i32) : Point =\n  a" with
    | Ok [ { Expr = FunctionDefinitionExpression (FunctionDefinition details) } ] ->
        Assert.Equal(UserDefined "Point", details.Type)
    | other -> Assert.Fail($"Unexpected parse: {other}")

// -- Registration & annotations (6.8) --

[<Fact>]
let ``Struct param annotation resolves to struct type`` () =
    let defs = lowerOk <| pointDecl + """
let getX (p: Point) : i32 =
  p.x
"""
    let fn = findFunction "getX" defs
    Assert.Equal(UserDefined "Point", fn.Parameters.Head.Type)
    Assert.Equal(I32, fn.ReturnType)

[<Fact>]
let ``Struct type name is module qualified`` () =
    match compileSource [ "geo.fu", pointDecl + """
let getX (p: Point) =
  p.x
"""
    ] with
    | Error e -> Assert.Fail(e)
    | Ok defs ->
        let fn = findFunction "getX" defs
        Assert.Equal(UserDefined "Geo.Point", fn.Parameters.Head.Type)
        let structDef = defs |> List.pick (function TopStruct s -> Some s | _ -> None)
        Assert.Equal(ModulePath [ "Geo" ], structDef.ModulePath)

[<Fact>]
let ``Struct declared in a mod block is qualified by that module`` () =
    match compileSource [ "main.fu", """
mod Shapes
  struct Point {
    x: i32
    y: i32
  }

  let getY (p: Point) =
    p.y
"""
    ] with
    | Error e -> Assert.Fail(e)
    | Ok defs ->
        Assert.Equal(UserDefined "Shapes.Point", (findFunction "getY" defs).Parameters.Head.Type)

[<Fact>]
let ``Unknown type in parameter annotation is an error`` () =
    let err = lowerError "let f (p: Pointt) =\n  1"
    Assert.Contains("unknown type 'Pointt'", err)

[<Fact>]
let ``Unknown field type in struct declaration is an error`` () =
    let err = lowerError "struct Foo {\n  a: Bar\n}"
    Assert.Contains("unknown type 'Bar'", err)

[<Fact>]
let ``Struct used before its declaration is an error`` () =
    let err = lowerError ("let f (p: Point) =\n  1\n" + pointDecl)
    Assert.Contains("unknown type 'Point'", err)

[<Fact>]
let ``Duplicate field in struct declaration is an error`` () =
    let err = lowerError "struct Foo {\n  a: i32\n  a: i32\n}"
    Assert.Contains("duplicate field 'a'", err)

[<Fact>]
let ``Return annotation mismatch is an error`` () =
    let err = lowerError (pointDecl + "let f (a: i32) : Point =\n  a\n")
    Assert.Contains("annotated as Point but has type i32", err)

// -- Construction (6.9) --

[<Fact>]
let ``Construction infers struct return and constrains params`` () =
    let fn = lowerOk (pointDecl + "let make a b =\n  Point { y = b; x = a }\n") |> findFunction "make"
    Assert.Equal(UserDefined "Point", fn.ReturnType)
    Assert.Equal<TypeDefinitions list>([ I32; I32 ], fn.Parameters |> List.map _.Type)

[<Fact>]
let ``Field type mismatch is an error`` () =
    let err = lowerError (pointDecl + "let make n =\n  Point { x = 1.5; y = 2 }\n")
    Assert.Contains("field 'x' of 'Point' expects i32, got double", err)

[<Fact>]
let ``Missing field is an error`` () =
    let err = lowerError (pointDecl + "let make n =\n  Point { x = 1 }\n")
    Assert.Contains("missing field(s) 'y' in 'Point'", err)

[<Fact>]
let ``Extra field is an error`` () =
    let err = lowerError (pointDecl + "let make n =\n  Point { x = 1; y = 2; z = 3 }\n")
    Assert.Contains("struct 'Point' has no field 'z'", err)

[<Fact>]
let ``Duplicate field in construction is an error`` () =
    let err = lowerError (pointDecl + "let make n =\n  Point { x = 1; x = 2; y = 3 }\n")
    Assert.Contains("field 'x' is given more than once in 'Point'", err)

[<Fact>]
let ``Unknown struct in construction is an error`` () =
    let err = lowerError "let make n =\n  Vec { x = 1 }\n"
    Assert.Contains("unknown struct type 'Vec'", err)

[<Fact>]
let ``Nested struct field must have the declared struct type`` () =
    let source = pointDecl + """
struct Segment {
  start: Point
  finish: Point
}

let make n =
  Segment { start = Point { x = 1; y = 2 }; finish = 3 }
"""
    Assert.Contains("field 'finish' of 'Segment' expects Point, got i32", lowerError source)

// -- Field access (6.10) --

[<Fact>]
let ``Dotted name on a parameter becomes field access`` () =
    let fn = lowerOk (pointDecl + "let getY (p: Point) =\n  p.y\n") |> findFunction "getY"
    match fn.Body with
    | [ { Expr = FieldAccessExpression { Target = { Expr = IdentifierExpression "p" }; FieldName = "y" } } ] -> ()
    | other -> Assert.Fail($"Unexpected body: {other}")

[<Fact>]
let ``Field access on unannotated param infers the struct`` () =
    let fn = lowerOk (pointDecl + "let sum p =\n  p.x + p.y\n") |> findFunction "sum"
    Assert.Equal(UserDefined "Point", fn.Parameters.Head.Type)
    Assert.Equal(I32, fn.ReturnType)

[<Fact>]
let ``Chained field access resolves nested struct fields`` () =
    let source = """
struct Inner {
  value: double
}

struct Outer {
  inner: Inner
}

let get (o: Outer) =
  o.inner.value
"""
    let fn = lowerOk source |> findFunction "get"
    Assert.Equal(Double, fn.ReturnType)
    match fn.Body with
    | [ { Expr = FieldAccessExpression { Target = { Expr = FieldAccessExpression { Target = { Expr = IdentifierExpression "o" }; FieldName = "inner" } }; FieldName = "value" } } ] -> ()
    | other -> Assert.Fail($"Unexpected body: {other}")

[<Fact>]
let ``Field access on a let-bound struct`` () =
    let fn = lowerOk (pointDecl + "let main args =\n  let p = Point { x = 40; y = 2 }\n  p.x + p.y\n") |> findFunction "main"
    Assert.Equal(I32, fn.ReturnType)

[<Fact>]
let ``Unknown field access is an error`` () =
    let err = lowerError (pointDecl + "let getZ (p: Point) =\n  p.z\n")
    Assert.Contains("struct 'Point' has no field 'z'", err)

[<Fact>]
let ``Field access on non-struct is an error`` () =
    let err = lowerError "let f (n: i32) =\n  n.x\n"
    Assert.Contains("cannot access field 'x' on non-struct type i32", err)

[<Fact>]
let ``Struct field type flows into arithmetic`` () =
    let err = lowerError (pointDecl + "let f (p: Point) =\n  p.x + 1.5\n")
    Assert.Contains("type mismatch", err)

[<Fact>]
let ``Qualified module call still resolves alongside field access`` () =
    match compileSource [
        "math.fu", "let add x y =\n  x + y\n"
        "main.fu", pointDecl + """
let main args =
  let p = Point { x = 20; y = 22 }
  Math.add p.x p.y
"""
    ] with
    | Error e -> Assert.Fail(e)
    | Ok defs ->
        let main = findFunction "main" defs
        match (List.last main.Body).Expr with
        | FunctionCallExpression call ->
            Assert.Equal("Math.add", call.FunctionName)
            match call.Arguments |> List.map _.Expr with
            | [ FieldAccessExpression _; FieldAccessExpression _ ] -> ()
            | other -> Assert.Fail($"Unexpected args: {other}")
        | other -> Assert.Fail($"Unexpected body: {other}")

[<Fact>]
let ``Nested function captures struct param used through field access`` () =
    let defs = lowerOk <| pointDecl + """
let outer (p: Point) =
  let inner n =
    p.x + n
  inner 1
"""
    let inner = findFunction "outer$inner" defs
    Assert.Equal<string list>([ "p"; "n" ], inner.Parameters |> List.map _.Name)

// -- Emitted .fso --

[<Fact>]
let ``Roundtrip emits StructConstruct and FieldAccess with resolved types`` () =
    let defs = lowerOk <| pointDecl + """
let make a b =
  Point { x = a; y = b }

let getY (p: Point) =
  p.y
"""
    let tmp = Path.GetTempFileName() + ".fso"
    try
        FsoWriter.writeFso tmp "test.fu" Map.empty defs
        let m = Furst.FurstModule.Parser.ParseFrom((File.ReadAllBytes tmp).[8..])
        let fn name = m.Definitions |> Seq.find (fun d -> d.Function <> null && d.Function.Name = name)
        let construct = (fn "make").Function.Body.[0]
        Assert.Equal(Furst.Expression.KindOneofCase.StructConstruct, construct.KindCase)
        Assert.Equal("Point", construct.StructConstruct.StructName)
        Assert.Equal("Point", construct.ResolvedType.UserDefined)
        Assert.Equal("Point", (fn "make").Function.ReturnType.UserDefined)
        let access = (fn "getY").Function.Body.[0]
        Assert.Equal(Furst.Expression.KindOneofCase.FieldAccess, access.KindCase)
        Assert.Equal("y", access.FieldAccess.FieldName)
        Assert.Equal("p", access.FieldAccess.Target.Identifier)
        Assert.Equal(Furst.BuiltinType.Types.Kind.I32, access.ResolvedType.Builtin.Kind)
    finally
        if File.Exists tmp then File.Delete tmp
