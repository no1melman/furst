module Furst.Tests.Parse.Ast.ControlFlowParserTests

open Xunit
open Types
open Ast
open TokenCombinators

let rec private render (expr: Expression) : string =
    let body (exprs: Expression list) = exprs |> List.map render |> String.concat "; "
    match expr with
    | IfExpression { Condition = c; Then = t; Else = [] } -> $"(if {render c} then {body t})"
    | IfExpression ifExpr -> $"(if {render ifExpr.Condition} then {body ifExpr.Then} else {body ifExpr.Else})"
    | OperatorExpression op -> $"({render op.Left} {TypeInference.operatorSymbol op.Operator} {render op.Right})"
    | FunctionCallExpression call -> "(" + System.String.Join(" ", call.FunctionName :: (call.Arguments |> List.map render)) + ")"
    | IdentifierExpression name -> name
    | LiteralExpression (IntLiteral i) -> string i
    | LiteralExpression UnitLiteral -> "()"
    | LetBindingExpression lb -> $"let {lb.Name} = {render lb.Value}"
    | other -> $"%A{other}"

let private parseNodes (source: string) =
    match Lexer.tokenise "test" source with
    | Error e -> Error e
    | Ok rows ->
        match RowParser.parseFile rows emptyState with
        | Error e -> Error e.Message
        | Ok (nodes, _) -> Ok (nodes |> List.map _.Expr)

let private functionsOf (source: string) =
    match parseNodes source with
    | Ok nodes -> nodes |> List.choose functionDetailsOf
    | Error e -> failwith e

let private bodyOf (source: string) =
    match functionsOf source with
    | [ details ] -> let (BodyExpression body) = details.Body in body |> List.map render
    | other -> failwith $"expected one function, got {other}"

let private parseError (source: string) =
    match parseNodes source with
    | Ok nodes -> failwith $"expected a parse error, got {nodes}"
    | Error e -> e

[<Fact>]
let ``Single-line if then else`` () =
    Assert.Equal<string list>([ "(if (x < 0) then 1 else 2)" ], bodyOf "let f x =\n  if x < 0 then 1 else 2\n")

[<Fact>]
let ``Function with an inline body`` () =
    Assert.Equal<string list>([ "(if (x < 0) then 0 else x)" ], bodyOf "let abs x = if x < 0 then 0 else x\n")

[<Fact>]
let ``Single-line elif chain nests in else`` () =
    Assert.Equal<string list>(
        [ "(if (n < 0) then 1 else (if (n = 0) then 2 else 3))" ],
        bodyOf "let f n =\n  if n < 0 then 1 elif n = 0 then 2 else 3\n")

[<Fact>]
let ``If without else`` () =
    Assert.Equal<string list>([ "(if c then (g 1))"; "0" ], bodyOf "let f c =\n  if c then g 1\n  0\n")

[<Fact>]
let ``Indented if elif else with four-space indentation`` () =
    let source = """
let classify n =
    if n < 0 then
        1
    elif n = 0 then
        2
    else
        3
"""
    Assert.Equal<string list>([ "(if (n < 0) then 1 else (if (n = 0) then 2 else 3))" ], bodyOf source)

[<Fact>]
let ``Indented branches hold several expressions`` () =
    let source = """
let f n =
    if n > 0 then
        let y = n * 2
        y + 1
    else
        0
"""
    Assert.Equal<string list>([ "(if (n > 0) then let y = (n * 2); (y + 1) else 0)" ], bodyOf source)

[<Fact>]
let ``Inline then with else on the next row`` () =
    Assert.Equal<string list>(
        [ "(if c then 1 else (if d then 2 else 3))" ],
        bodyOf "let f c d =\n  if c then 1\n  else if d then 2\n  else 3\n")

[<Fact>]
let ``Else if with indented branch`` () =
    let source = """
let f c d =
    if c then 1
    else if d then
        2
    else
        3
"""
    Assert.Equal<string list>([ "(if c then 1 else (if d then 2 else 3))" ], bodyOf source)

[<Fact>]
let ``Nested if in a then branch`` () =
    Assert.Equal<string list>(
        [ "(if a then (if b then 1 else 2) else 3)" ],
        bodyOf "let f a b =\n  if a then if b then 1 else 2 else 3\n")

[<Fact>]
let ``Parenthesised if as a function argument`` () =
    Assert.Equal<string list>([ "(g (if c then 1 else 2) 3)" ], bodyOf "let f c =\n  g (if c then 1 else 2) 3\n")

[<Fact>]
let ``If as a let value`` () =
    let source = """
let f c =
    let x = if c then 1 else 2
    let y =
        if c then
            3
        else
            4
    x + y
"""
    Assert.Equal<string list>(
        [ "let x = (if c then 1 else 2)"; "let y = (if c then 3 else 4)"; "(x + y)" ], bodyOf source)

[<Fact>]
let ``Unit literal and unit argument`` () =
    Assert.Equal<string list>([ "(g ())"; "()" ], bodyOf "let f x =\n  g ()\n  ()\n")

[<Fact>]
let ``let rec marks the function recursive`` () =
    match functionsOf "let rec loop n =\n  loop n\n" with
    | [ details ] ->
        Assert.Equal("loop", details.Identifier)
        Assert.Equal(Recursive, details.Recursion)
    | other -> Assert.Fail($"unexpected {other}")

[<Fact>]
let ``and joins the let rec group`` () =
    let source = """
let rec isEven n = if n = 0 then true else isOdd (n - 1)
and isOdd n = if n = 0 then false else isEven (n - 1)

let other x = x
"""
    let recursion = functionsOf source |> List.map (fun details -> details.Identifier, details.Recursion)
    Assert.Equal<(string * Recursion) list>(
        [ "isEven", Recursive; "isOdd", AndRecursive; "other", NonRecursive ], recursion)

[<Fact>]
let ``and inside a function body`` () =
    let source = """
let outer x =
    let rec ping n = if n = 0 then x else pong (n - 1)
    and pong n = ping n
    ping 3
"""
    match functionsOf source with
    | [ outer ] ->
        let (BodyExpression body) = outer.Body
        let nested = body |> List.choose functionDetailsOf |> List.map (fun details -> details.Identifier, details.Recursion)
        Assert.Equal<(string * Recursion) list>([ "ping", Recursive; "pong", AndRecursive ], nested)
    | other -> Assert.Fail($"unexpected {other}")

[<Fact>]
let ``and without let rec is an error`` () =
    Assert.Contains("'and' must follow a 'let rec' function", parseError "let f x = x\nand g x = x\n")

[<Fact>]
let ``let rec on a value is an error`` () =
    Assert.Contains("only functions can be recursive", parseError "let rec x = 5\n")

[<Fact>]
let ``else without if is an error`` () =
    Assert.Contains("'else' without a matching 'if'", parseError "let f x =\n  else 1\n")

[<Fact>]
let ``Second else is an error`` () =
    Assert.Contains("already has an 'else' branch", parseError "let f c =\n  if c then 1 else 2\n  else 3\n")

[<Fact>]
let ``if without then is an error`` () =
    Assert.Contains("Expected 'then'", parseError "let f c =\n  if c 1 else 2\n")
