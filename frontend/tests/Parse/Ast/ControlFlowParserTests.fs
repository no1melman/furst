module Furst.Tests.Parse.Ast.ControlFlowParserTests

open Xunit
open Types
open Ast
open TokenCombinators

let rec private render (expr: ExpressionNode) : string =
    let body (exprs: ExpressionNode list) = exprs |> List.map render |> String.concat "; "
    match expr.Expr with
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
        | Ok (nodes, _) -> Ok nodes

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
let rec isEven n = n = 0 then true | isOdd (n - 1)
and isOdd n = n = 0 then false | isEven (n - 1)

let other x = x
"""
    let recursion = functionsOf source |> List.map (fun details -> details.Identifier, details.Recursion)
    Assert.Equal<(string * Recursion) list>(
        [ "isEven", Recursive; "isOdd", AndRecursive; "other", NonRecursive ], recursion)

[<Fact>]
let ``and inside a function body`` () =
    let source = """
let outer x =
    let rec ping n = n = 0 then x | pong (n - 1)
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
let ``then with a false branch`` () =
    Assert.Equal<string list>([ "(if (x < 0) then 1 else 2)" ], bodyOf "let f x = x < 0 then 1 | 2\n")

[<Fact>]
let ``then chain nests to the right`` () =
    Assert.Equal<string list>(
        [ "(if (n < 0) then -1 else (if (n = 0) then 0 else 1))" ],
        bodyOf "let f n = n < 0 then -1 | n = 0 then 0 | 1\n")

[<Fact>]
let ``then has the lowest precedence`` () =
    Assert.Equal<string list>([ "(if ((a + b) < c) then a else b)" ], bodyOf "let f a b c = a + b < c then a | b\n")

[<Fact>]
let ``then without a false branch`` () =
    Assert.Equal<string list>([ "(if c then (g 1))"; "0" ], bodyOf "let f c =\n  c then g 1\n  0\n")

[<Fact>]
let ``then as a let value`` () =
    Assert.Equal<string list>([ "let x = (if (a < b) then a else b)"; "x" ], bodyOf "let f a b =\n  let x = a < b then a | b\n  x\n")

[<Fact>]
let ``Parenthesised then as a function argument`` () =
    Assert.Equal<string list>([ "(g (if c then 1 else 2))" ], bodyOf "let f c = g (c then 1 | 2)\n")

[<Fact>]
let ``Parenthesised then inside a then branch`` () =
    Assert.Equal<string list>([ "(if a then (if b then 1 else 2) else 3)" ], bodyOf "let f a b = a then (b then 1 | 2) | 3\n")

[<Fact>]
let ``Bare then inside a then branch is an error`` () =
    Assert.Contains("needs parentheses", parseError "let f a b = a then b then 1 | 2\n")

[<Fact>]
let ``then chain on continuation rows`` () =
    Assert.Equal<string list>(
        [ "(if (n < 0) then -1 else (if (n = 0) then 0 else 1))" ],
        bodyOf "let f n =\n  n < 0 then -1\n  | n = 0 then 0\n  | 1\n")

[<Fact>]
let ``Row after a continuation is the next expression`` () =
    Assert.Equal<string list>([ "(if c then (g 1) else (g 2))"; "0" ], bodyOf "let f c =\n  c then g 1\n  | g 2\n  0\n")

[<Fact>]
let ``let value continues onto a pipe row`` () =
    Assert.Equal<string list>([ "let x = (if (a < b) then a else b)"; "x" ], bodyOf "let f a b =\n  let x = a < b then a\n  | b\n  x\n")

[<Fact>]
let ``Pipe row with an indented block is an error`` () =
    Assert.Contains("can't be an indented block", parseError "let f c =\n  c then 1\n  |\n    2\n")

[<Fact>]
let ``Pipe row with nothing above is an error`` () =
    Assert.Contains("must continue a 'then'", parseError "let f c =\n  | 1\n")

[<Fact>]
let ``Pipe row under an indented block is an error`` () =
    Assert.Contains("row that has an indented block", parseError "let f c =\n  let x =\n    1\n  | 2\n")

[<Fact>]
let ``if is reserved and points at then`` () =
    Assert.Contains("'if' is not Furst syntax; write `cond then a | b`", parseError "let f c =\n  let x = if c then 1 else 2\n  x\n")

[<Fact>]
let ``else after a then branch points at the pipe`` () =
    Assert.Contains("'else' is not Furst syntax", parseError "let f x = x then 1 else 2\n")

[<Fact>]
let ``elif after a then branch points at the pipe`` () =
    Assert.Contains("'elif' is not Furst syntax", parseError "let f x = x then 1 elif x then 2\n")
