module Furst.Tests.Parse.Ast.CoreExpressionParserTests

open Xunit
open Types
open Ast
open TokenCombinators

let private symbol (operator: Operator) =
    match operator with
    | Add -> "+" | Subtract -> "-" | Multiply -> "*" | Divide -> "/" | Remainder -> "%"
    | Equal -> "=" | NotEqual -> "<>" | Less -> "<" | Greater -> ">" | LessOrEqual -> "<=" | GreaterOrEqual -> ">="
    | LogicalAnd -> "&&" | LogicalOr -> "||"
    | BitwiseAnd -> "&&&" | BitwiseOr -> "|||" | BitwiseXor -> "^^^" | ShiftLeft -> "<<<" | ShiftRight -> ">>>"

let rec private render (expr: ExpressionNode) : string =
    match expr.Expr with
    | OperatorExpression op -> $"({render op.Left} {symbol op.Operator} {render op.Right})"
    | FunctionCallExpression { FunctionName = "op_pipe_gt"; Arguments = [ l; r ] } -> $"({render l} |> {render r})"
    | FunctionCallExpression call -> "(" + System.String.Join(" ", call.FunctionName :: (call.Arguments |> List.map render)) + ")"
    | IdentifierExpression name -> name
    | UnaryExpression (Not, inner) -> $"(not {render inner})"
    | UnaryExpression (BitwiseNot, inner) -> $"(~~~{render inner})"
    | NegateExpression inner -> $"(-{render inner})"
    | ConversionExpression (target, inner) -> $"({typeName target} {render inner})"
    | LiteralExpression (IntLiteral i) -> string i
    | other -> $"%A{other}"

let private parseNodes (source: string) =
    match Lexer.tokenise "test" source with
    | Error e -> Error e
    | Ok rows ->
        match RowParser.parseFile rows emptyState with
        | Error e -> Error $"{e.Message} at {e.Line} {e.Column}"
        | Ok (nodes, _) -> Ok nodes

let private parseValue (source: string) : Result<ExpressionNode, string> =
    parseNodes source
    |> Result.bind (fun nodes ->
        match (List.last nodes).Expr with
        | LetBindingExpression binding -> Ok binding.Value
        | other -> Error $"expected let binding, got {other}")

let private parseExpr (expr: string) = parseValue $"let x = {expr}"

let private parsesTo (expected: string) (expr: string) =
    match parseExpr expr with
    | Ok value -> Assert.Equal(expected, render value)
    | Error e -> Assert.Fail($"parse of '{expr}' failed: {e}")

let private parseError (source: string) =
    match parseValue source with
    | Ok value -> failwith $"expected parse error, got {value}"
    | Error e -> e

// ADR-0012 §3, lowest to highest
let private levels =
    [ [ "||" ]
      [ "&&" ]
      [ "="; "<>"; "<"; ">"; "<="; ">=" ]
      [ "|||"; "^^^" ]
      [ "&&&" ]
      [ "<<<"; ">>>" ]
      [ "+"; "-" ]
      [ "*"; "/"; "%" ] ]

let levelPairs : obj[] seq =
    seq {
        for low in 0 .. levels.Length - 1 do
            for high in low + 1 .. levels.Length - 1 do
                for lowOp in levels.[low] do
                    for highOp in levels.[high] do
                        yield [| box lowOp; box highOp |]
    }

let sameLevelPairs : obj[] seq =
    seq {
        for level in levels do
            for first in level do
                for second in level do
                    yield [| box first; box second |]
    }

[<Theory>]
[<MemberData(nameof levelPairs)>]
let ``Higher level binds tighter on the right`` (lowOp: string, highOp: string) =
    parsesTo $"(a {lowOp} (b {highOp} c))" $"a {lowOp} b {highOp} c"

[<Theory>]
[<MemberData(nameof levelPairs)>]
let ``Higher level binds tighter on the left`` (lowOp: string, highOp: string) =
    parsesTo $"((a {highOp} b) {lowOp} c)" $"a {highOp} b {lowOp} c"

[<Theory>]
[<MemberData(nameof sameLevelPairs)>]
let ``Same level is left associative`` (first: string, second: string) =
    parsesTo $"((a {first} b) {second} c)" $"a {first} b {second} c"

[<Fact>]
let ``User operators stay below logical or`` () =
    let source = "let (|>) a b =\n  a\nlet x = a |> b || c |> d"
    match parseValue source with
    | Ok value -> Assert.Equal("((a |> (b || c)) |> d)", render value)
    | Error e -> Assert.Fail(e)

[<Fact>]
let ``Unary operators bind tighter than binary`` () =
    parsesTo "((not a) && b)" "not a && b"
    parsesTo "((-a) * b)" "-a * b"
    parsesTo "((~~~a) &&& b)" "~~~a &&& b"

[<Fact>]
let ``Application binds tighter than unary`` () =
    parsesTo "(not (f a))" "not f a"
    parsesTo "(~~~(f a))" "~~~f a"

[<Fact>]
let ``Parentheses override precedence`` () =
    parsesTo "((a || b) && c)" "(a || b) && c"

[<Fact>]
let ``Equality in expression position after let binding`` () =
    parsesTo "(a = 1)" "a = 1"

[<Fact>]
let ``Primitive type name applied to one argument is a conversion`` () =
    parsesTo "((u8 a) + b)" "u8 a + b"
    parsesTo "(i64 (f a))" "i64 (f a)"
    parsesTo "(char 65)" "char 65"

[<Fact>]
let ``Conversion with two arguments is an error`` () =
    Assert.Contains("conversion 'u8' takes exactly one argument", parseError "let x = u8 a b")

[<Fact>]
let ``There is no conversion to bool`` () =
    Assert.Contains("no conversion to bool", parseError "let x = bool a")

[<Fact>]
let ``Trailing tokens are an error`` () =
    Assert.Contains("Unexpected", parseError "let x = a + b )")

let private literalOf (expr: string) =
    match parseExpr expr with
    | Ok { Expr = LiteralExpression lit } -> lit
    | other -> failwith $"expected literal, got {other}"

[<Fact>]
let ``Literals carry their type`` () =
    Assert.Equal(BoolLiteral true, literalOf "true")
    Assert.Equal(CharLiteral 97, literalOf "'a'")
    Assert.Equal(SizedIntLiteral (200I, U8), literalOf "200uy")
    Assert.Equal(SizedIntLiteral (9000000000I, I64), literalOf "9000000000L")
    Assert.Equal(Float32Literal 1.5f, literalOf "1.5f")
    Assert.Equal(IntLiteral 42, literalOf "42")

[<Fact>]
let ``Negative literals fold within range`` () =
    Assert.Equal(SizedIntLiteral (-128I, I8), literalOf "-128y")
    Assert.Equal(IntLiteral System.Int32.MinValue, literalOf "-2147483648")
    Assert.Equal(SizedIntLiteral (18446744073709551615I, U64), literalOf "18446744073709551615UL")

[<Theory>]
[<InlineData("300uy", "literal 300 is out of range for u8 (0 to 255)")>]
[<InlineData("128y", "literal 128 is out of range for i8 (-128 to 127)")>]
[<InlineData("-5uy", "literal -5 is out of range for u8")>]
[<InlineData("2147483648", "out of range for i32")>]
[<InlineData("65536us", "out of range for u16")>]
[<InlineData("18446744073709551616UL", "out of range for u64")>]
[<InlineData("0x1FFuy", "out of range for u8")>]
[<InlineData("1e39f", "out of range for float")>]
let ``Out of range literal is a compile error`` (literal: string, message: string) =
    Assert.Contains(message, parseError $"let x = {literal}")

[<Fact>]
let ``Out of range literal error points at the literal`` () =
    match parseNodes "let x = 1 + 300uy" with
    | Ok _ -> Assert.Fail("expected error")
    | Error e -> Assert.EndsWith("at Line 1L Column 13L", e)
