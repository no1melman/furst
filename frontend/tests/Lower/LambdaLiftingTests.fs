module Furst.Tests.LambdaLiftingTests

open Xunit
open Types
open Ast
open RowParser
open TokenCombinators
open Lowered

let lower (source: string) =
    match Lexer.tokenise "test.fu" source with
    | Error e -> failwith $"Parse error: {e}"
    | Ok rows ->
        let nodes =
            match RowParser.parseFile rows emptyState with
            | Error e -> failwith $"AST error: {e.Message}"
            | Ok (nodes, _) -> nodes
        let ctx = { ProjectType = Executable; EntryPoint = Some Pipeline.EntryPointName; ModulePath = ModulePath [] }
        match Pipeline.lower ctx nodes with
        | Ok defs -> defs
        | Error e -> failwith $"Type error: {e}"

[<Fact>]
let ``Simple function with multiline body lowers to single top-level def`` () =
    let defs = lower """
let add x y =
  x + y
"""
    Assert.Equal(1, defs.Length)
    match defs.[0] with
    | TopFunction functionDef ->
        Assert.Equal("add", functionDef.Name)
        Assert.Equal(2, functionDef.Parameters.Length)
        Assert.Equal("x", functionDef.Parameters.[0].Name)
        Assert.Equal("y", functionDef.Parameters.[1].Name)
        Assert.NotEmpty(functionDef.Body)
    | _ -> failwith "expected function"

[<Fact>]
let ``Nested function gets lambda-lifted with mangled name`` () =
    let defs = lower """
let outer x =
  let inner y =
    y
  inner 5
"""
    let names = defs |> List.map (function TopFunction functionDef -> functionDef.Name | TopExtern ext -> ext.Name | TopStruct structDef -> structDef.Name)
    Assert.Contains("outer$inner", names)
    Assert.Contains("outer", names)

[<Fact>]
let ``Lambda-lifted function gets own params`` () =
    let defs = lower """
let outer x =
  let inner y =
    y
  inner 5
"""
    let inner = defs |> List.pick (function TopFunction functionDef when functionDef.Name = "outer$inner" -> Some functionDef | _ -> None)
    let paramNames = inner.Parameters |> List.map (fun param -> param.Name)
    Assert.Contains("y", paramNames)

[<Fact>]
let ``Lambda-lifted function captures outer params when used in body`` () =
    let defs = lower """
let outer x =
  let inner y =
    x + y
  inner 5
"""
    let inner = defs |> List.pick (function TopFunction functionDef when functionDef.Name = "outer$inner" -> Some functionDef | _ -> None)
    let paramNames = inner.Parameters |> List.map (fun param -> param.Name)
    // inner should have captured 'x' + own param 'y'
    Assert.Contains("x", paramNames)
    Assert.Contains("y", paramNames)
    Assert.Equal(2, inner.Parameters.Length)

[<Fact>]
let ``Multiple top-level functions stay flat`` () =
    let defs = lower """
let foo a =
  a

let bar b =
  b
"""
    let names = defs |> List.map (function TopFunction functionDef -> functionDef.Name | TopExtern ext -> ext.Name | TopStruct structDef -> structDef.Name)
    Assert.Contains("foo", names)
    Assert.Contains("bar", names)

[<Fact>]
let ``Let binding at top level becomes zero-param function`` () =
    let defs = lower "let x = 42"
    Assert.Equal(1, defs.Length)
    match defs.[0] with
    | TopFunction functionDef ->
        Assert.Equal("x", functionDef.Name)
        Assert.Empty(functionDef.Parameters)
    | _ -> failwith "expected function"

[<Fact>]
let ``Multiple nested functions all get hoisted`` () =
    let defs = lower """
let compute a =
  let step1 x =
    x
  let step2 y =
    y
  step1 a
"""
    let names = defs |> List.map (function TopFunction functionDef -> functionDef.Name | TopExtern ext -> ext.Name | TopStruct structDef -> structDef.Name)
    Assert.Contains("compute$step1", names)
    Assert.Contains("compute$step2", names)
    Assert.Contains("compute", names)
    Assert.Equal(3, defs.Length)

let private functionNamed (name: string) (defs: TopLevelDef list) =
    defs |> List.pick (function TopFunction functionDef when functionDef.Name = name -> Some functionDef | _ -> None)

let private paramsOf (functionDef: LoweredFunctionDef) =
    functionDef.Parameters |> List.map (fun param -> param.Name, param.Type)

let rec private callsTo (name: string) (node: ExpressionNode) : ExpressionNode list list =
    match node.Expr with
    | FunctionCallExpression call when call.FunctionName = name -> [ call.Arguments ] @ List.collect (callsTo name) call.Arguments
    | expr -> children expr |> List.collect (callsTo name)

[<Fact>]
let ``Nested function captures an enclosing let`` () =
    let defs = lower """
let outer (x: i64) =
  let k = x * 2L
  let inner y =
    y + k
  inner 5L
"""
    Assert.Equal<(string * TypeDefinitions) list>([ "k", I64; "y", I64 ], paramsOf (functionNamed "outer$inner" defs))
    match (functionNamed "outer" defs).Body |> List.collect (callsTo "outer$inner") with
    | [ [ { Expr = IdentifierExpression "k" }; _ ] ] -> ()
    | other -> Assert.Fail($"unexpected call {other}")

[<Fact>]
let ``Captured lets pass through recursive calls and calls between nested functions`` () =
    let defs = lower """
let outer (n: i64) =
  let step = 3u
  let rec go acc i =
    i > n then acc | go (acc + step) (i + 1L)
  let twice v =
    go v 0L + go 0u 0L
  twice 1u
"""
    Assert.Equal<(string * TypeDefinitions) list>([ "n", I64; "step", U32; "acc", U32; "i", I64 ], paramsOf (functionNamed "outer$go" defs))
    Assert.Equal<(string * TypeDefinitions) list>([ "n", I64; "step", U32; "v", U32 ], paramsOf (functionNamed "outer$twice" defs))
    let go = functionNamed "outer$go" defs
    for args in go.Body |> List.collect (callsTo "outer$go") do
        Assert.Equal<Expression list>([ IdentifierExpression "n"; IdentifierExpression "step" ], args |> List.take 2 |> List.map _.Expr)

[<Fact>]
let ``Let defined after a nested function is not captured`` () =
    let defs = lower """
let outer x =
  let inner y =
    y + 1
  let later = 2
  inner later
"""
    Assert.Equal<string list>([ "y" ], (functionNamed "outer$inner" defs).Parameters |> List.map _.Name)

let private lowerWith (source: string) =
    match Furst.Tests.CompileHelper.compileSource [ "main.fu", source ] with
    | Ok defs -> defs |> List.choose (function TopFunction fn -> Some fn.Name | _ -> None)
    | Error e -> failwith $"expected it to compile: {e}"

[<Fact>]
let ``Lifted functions sit right before the function they were written in`` () =
    let source = """
let half x = x / 2

let first x =
  let a y = half y
  a x

let second x =
  let b y =
    let c z = first z
    c y
  b x
"""
    Assert.Equal<string list>([ "half"; "first$a"; "first"; "second$b$c"; "second$b"; "second" ], lowerWith source)

[<Theory>]
[<InlineData("let rec walk n =\n  let next x = walk (x - 1)\n  n < 1 then 0 | next n\n")>]
[<InlineData("let rec ping n =\n  let next x = pong x\n  n < 1 then 0 | next (n - 1)\nand pong n = ping n\n")>]
[<InlineData("let outer n =\n  let rec walk m =\n    let next x = walk (x - 1)\n    m < 1 then 0 | next m\n  walk n\n")>]
let ``A nested function can call the recursive functions around it`` (source: string) =
    lowerWith source |> ignore

[<Theory>]
[<InlineData("let f x =\n  let g y = later y\n  g x\n\nlet later x = x + 1\n", "later")>]
[<InlineData("let f x =\n  let g y = f y\n  g x\n", "f")>]
let ``A nested function can't call what its parent can't`` (source: string, name: string) =
    match Furst.Tests.CompileHelper.compileSource [ "main.fu", source ] with
    | Ok _ -> Assert.Fail "expected a compile error"
    | Error e -> Assert.Contains($"forward reference to undeclared symbol '{name}' in 'f$g'", e)
