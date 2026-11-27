module Furst.Tests.Check.ControlFlowInferenceTests

open Xunit
open Types
open Ast
open Lowered
open Furst.Tests.CompileHelper

let private compile (source: string) = compileSource [ "main.fu", source ]

let private functionNamed (name: string) (defs: TopLevelDef list) =
    defs |> List.pick (function
        | TopFunction fn when fn.Name = name -> Some fn
        | _ -> None)

let private compileOk (source: string) =
    match compile source with
    | Ok defs -> defs
    | Error e -> failwith $"should compile: {e}"

let private signatureOf (name: string) (source: string) =
    let fn = compileOk source |> functionNamed name
    fn.Parameters |> List.map _.Type, fn.ReturnType

let private typeError (source: string) =
    match compile source with
    | Ok _ -> failwith "expected a type error"
    | Error e -> e

// -- unit --

[<Fact>]
let ``Unit literal has type unit`` () =
    Assert.Equal(Unit, snd (signatureOf "f" "let f (x: i32) =\n  ()\n"))

[<Fact>]
let ``ignore gives unit`` () =
    Assert.Equal(Unit, snd (signatureOf "f" "let f (x: i32) =\n  ignore (x + 1)\n"))

[<Fact>]
let ``ignore can be shadowed by a user function`` () =
    Assert.Equal(I64, snd (signatureOf "f" "let ignore (x: i32) =\n  1L\n\nlet f (x: i32) =\n  ignore x\n"))

[<Fact>]
let ``Unit parameter annotation`` () =
    Assert.Equal<TypeDefinitions list * TypeDefinitions>(([ Unit ], I32), signatureOf "f" "let f (x: unit) =\n  1\n")

[<Fact>]
let ``Unit-returning calls can be sequenced`` () =
    let source = """
let log (x: i32) =
  ()

let f (x: i32) =
  log x
  log (x + 1)
  x
"""
    Assert.Equal(I32, snd (signatureOf "f" source))

[<Fact>]
let ``Discarded value is an error`` () =
    let error = typeError "let f (x: i32) =\n  x + 1\n  x\n"
    Assert.Contains("value is discarded; use `ignore`", error)
    Assert.Contains("i32", error)

[<Fact>]
let ``Discarded value inside an if branch is an error`` () =
    let error = typeError "let f (x: i32) =\n  if x > 0 then\n    x\n    1\n  else\n    2\n"
    Assert.Contains("value is discarded", error)

[<Fact>]
let ``Entry point args is unit`` () =
    let fn = compileOk "let main args =\n  0\n" |> functionNamed "main"
    Assert.Equal<TypeDefinitions list>([ Unit ], fn.Parameters |> List.map _.Type)
    Assert.Equal(I32, fn.ReturnType)

[<Fact>]
let ``Entry point args used as i32 is an error`` () =
    Assert.Contains("takes `args : unit`", typeError "let main (args: i32) =\n  args\n")

[<Fact>]
let ``Entry point returning unit is an error`` () =
    Assert.Contains("must return i32", typeError "let main args =\n  ()\n")

// -- if --

[<Fact>]
let ``If branches unify`` () =
    Assert.Equal<TypeDefinitions list * TypeDefinitions>(([ Bool; U8 ], U8), signatureOf "f" "let f c x =\n  if c then x else 1uy\n")

[<Fact>]
let ``Elif chain unifies every branch`` () =
    Assert.Equal(I64, snd (signatureOf "f" "let f n =\n  if n < 0 then -1L\n  elif n = 0 then 0L\n  else 1L\n"))

[<Fact>]
let ``If without else is unit`` () =
    Assert.Equal(Unit, snd (signatureOf "f" "let f c =\n  if c then ()\n"))

[<Fact>]
let ``If condition must be bool`` () =
    Assert.Contains("'if' condition needs bool, got i32", typeError "let f (x: i32) =\n  if x then 1 else 2\n")

[<Fact>]
let ``If branches with different types are an error`` () =
    Assert.Contains("'if' branches must have the same type, got i32 and bool", typeError "let f c =\n  if c then 1 else true\n")

[<Fact>]
let ``If without else needs a unit then branch`` () =
    Assert.Contains("'if' without 'else' must have a unit 'then' branch, got i32", typeError "let f c =\n  if c then 1\n  ()\n")

[<Fact>]
let ``Let inside a branch gets its type`` () =
    let source = """
let f (n: i64) =
  if n > 0L then
    let doubled = n * 2L
    doubled
  else
    0L
"""
    let fn = compileOk source |> functionNamed "f"
    match fn.Body with
    | [ { Expr = IfExpression { Then = [ { Expr = LetBindingExpression binding }; _ ] } } ] -> Assert.Equal(I64, binding.Type)
    | other -> Assert.Fail($"unexpected body {other}")

[<Fact>]
let ``Same let name in sibling branches keeps each branch's type`` () =
    let source = """
let f (c: bool) =
  if c then
    let v = 1.5
    i32 v
  else
    let v = 2
    v
"""
    let fn = compileOk source |> functionNamed "f"
    match fn.Body with
    | [ { Expr = IfExpression { Then = [ { Expr = LetBindingExpression thenLet }; _ ]; Else = [ { Expr = LetBindingExpression elseLet }; _ ] } } ] ->
        Assert.Equal(Double, thenLet.Type)
        Assert.Equal(I32, elseLet.Type)
    | other -> Assert.Fail($"unexpected body {other}")

[<Fact>]
let ``Same let name in sibling nested branches keeps each type`` () =
    let source = """
let f (c: bool) (d: bool) =
  if c then
    if d then
      let v = 1L
      i32 v
    else
      let v = 2uy
      i32 v
  else
    let v = true
    if v then 3 else 4
"""
    let lets =
        let rec collect (node: ExpressionNode) =
            match node.Expr with
            | LetBindingExpression binding -> [ binding.Type ]
            | expr -> children expr |> List.collect collect
        (compileOk source |> functionNamed "f").Body |> List.collect collect
    Assert.Equal<TypeDefinitions list>([ I64; U8; Bool ], lets)


// -- let rec --

[<Fact>]
let ``Recursive function`` () =
    let source = "let rec fib n =\n  if n < 2 then n else fib (n - 1) + fib (n - 2)\n"
    Assert.Equal<TypeDefinitions list * TypeDefinitions>(([ I32 ], I32), signatureOf "fib" source)

[<Fact>]
let ``Recursive function return type flows from the base case`` () =
    let source = "let rec loop (acc: i64) n =\n  if n = 0 then acc else loop (acc + 1L) (n - 1)\n"
    Assert.Equal<TypeDefinitions list * TypeDefinitions>(([ I64; I32 ], I64), signatureOf "loop" source)

[<Fact>]
let ``Mutually recursive functions`` () =
    let source = """
let rec isEven n = if n = 0 then true else isOdd (n - 1)
and isOdd n = if n = 0 then false else isEven (n - 1)
"""
    let defs = compileOk source
    Assert.Equal(Bool, (functionNamed "isEven" defs).ReturnType)
    Assert.Equal(Bool, (functionNamed "isOdd" defs).ReturnType)
    Assert.Equal<string list>([ "isEven"; "isOdd" ], (functionNamed "isEven" defs).RecursiveGroup)

[<Fact>]
let ``Recursive call with the wrong argument type is an error`` () =
    let error = typeError "let rec f (n: i32) =\n  if n = 0 then 0 else f true\n"
    Assert.Contains("type mismatch", error)

[<Fact>]
let ``Self reference without rec is an error`` () =
    let error = typeError "let countdown n =\n  if n = 0 then 0 else countdown (n - 1)\n"
    Assert.Contains("undeclared symbol 'countdown'", error)
    Assert.Contains("'let rec'", error)

[<Fact>]
let ``Forward reference to a later function still needs and`` () =
    let error = typeError "let rec f n = g n\n\nlet g n = n\n"
    Assert.Contains("forward reference to undeclared symbol 'g'", error)

[<Fact>]
let ``Nested self reference without rec is an error`` () =
    let error = typeError "let outer x =\n  let inner n = if n = 0 then x else inner (n - 1)\n  inner 3\n"
    Assert.Contains("undeclared symbol 'inner'", error)

[<Fact>]
let ``Nested functions get inferred types`` () =
    let source = """
let outer (limit: i64) =
  let rec isSmall n = if n = 0L then true else isSmall (n - 1L)
  isSmall limit
"""
    let defs = compileOk source
    let nested = functionNamed "outer$isSmall" defs
    Assert.Equal<TypeDefinitions list>([ I64 ], nested.Parameters |> List.map _.Type)
    Assert.Equal(Bool, nested.ReturnType)
    Assert.Equal(Bool, (functionNamed "outer" defs).ReturnType)

[<Fact>]
let ``Nested recursive function passes captured variables on recursive calls`` () =
    let source = """
let outer (limit: u8) =
  let rec go acc n =
    if n = limit then acc
    else go (acc + n) (n + 1uy)
  go 0uy 0uy
"""
    let defs = compileOk source
    let go = functionNamed "outer$go" defs
    Assert.Equal<string list>([ "limit"; "acc"; "n" ], go.Parameters |> List.map _.Name)
    Assert.Equal<TypeDefinitions list>([ U8; U8; U8 ], go.Parameters |> List.map _.Type)
    match go.Body with
    | [ { Expr = IfExpression { Else = [ { Expr = FunctionCallExpression call } ] } } ] ->
        Assert.Equal("outer$go", call.FunctionName)
        Assert.Equal(IdentifierExpression "limit", call.Arguments.Head.Expr)
    | other -> Assert.Fail($"unexpected body {other}")

[<Fact>]
let ``Nested mutual recursion shares captured variables`` () =
    let source = """
let outer (x: i32) =
  let rec ping n = if n = 0 then x else pong (n - 1)
  and pong n = ping n
  ping 3
"""
    let defs = compileOk source
    Assert.Equal<string list>([ "x"; "n" ], (functionNamed "outer$pong" defs).Parameters |> List.map _.Name)
    Assert.Equal<string list>([ "outer$ping"; "outer$pong" ], (functionNamed "outer$ping" defs).RecursiveGroup)

[<Fact>]
let ``Calling a nested function that captures passes the capture through`` () =
    let source = """
let outer (x: i32) =
  let addX y = x + y
  let twice z = addX (addX z)
  twice 1
"""
    let defs = compileOk source
    Assert.Equal<string list>([ "x"; "z" ], (functionNamed "outer$twice" defs).Parameters |> List.map _.Name)
