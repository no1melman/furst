module Commands.Ast

open System
open Ast
open RowParser
open TokenCombinators
open Spectre.Console

let rec printExpr (indent: int) (node: ExpressionNode) =
    let pad = String(' ', indent)
    match node.Expr with
    | LetBindingExpression letBinding ->
        printfn "%sLetBinding \"%s\" : %A" pad letBinding.Name letBinding.Type
        printExpr (indent + 2) letBinding.Value
    | FunctionDefinitionExpression (FunctionDefinition details) ->
        printfn "%sFunctionDef \"%s\" : %A (%A)" pad details.Identifier details.Type details.Recursion
        printfn "%s  Params" pad
        for param in details.Parameters do
            let (Types.Word word) = param.Name
            printfn "%s    Param \"%s\" : %A" pad word param.Type
        let (BodyExpression bodyExprs) = details.Body
        printfn "%s  Body" pad
        for bodyExpr in bodyExprs do
            printExpr (indent + 4) bodyExpr
    | FunctionCallExpression functionCall ->
        printfn "%sFunctionCall \"%s\"" pad functionCall.FunctionName
        for arg in functionCall.Arguments do
            printExpr (indent + 2) arg
    | OperatorExpression operation ->
        printfn "%sBinaryOp %A" pad operation.Operator
        printExpr (indent + 2) operation.Left
        printExpr (indent + 2) operation.Right
    | IdentifierExpression name ->
        printfn "%sIdentifier \"%s\"" pad name
    | LiteralExpression lit ->
        match lit with
        | IntLiteral i -> printfn "%sIntLiteral %d" pad i
        | FloatLiteral f -> printfn "%sFloatLiteral %g" pad f
        | StringLiteral s -> printfn "%sStringLiteral \"%s\"" pad s
        | BoolLiteral b -> printfn "%sBoolLiteral %b" pad b
        | CharLiteral c -> printfn "%sCharLiteral U+%04X" pad c
        | BytesLiteral bytes -> printfn $"{pad}BytesLiteral {Lexer.byteStringText bytes}"
        | SizedIntLiteral (value, kind) -> printfn "%sIntLiteral %O : %s" pad value (Types.typeName kind)
        | Float32Literal f -> printfn "%sFloatLiteral %g : float" pad f
        | UnitLiteral -> printfn "%sUnitLiteral" pad
    | IfExpression ifExpr ->
        printfn "%sIf" pad
        printExpr (indent + 2) ifExpr.Condition
        printfn "%s  Then" pad
        for expr in ifExpr.Then do
            printExpr (indent + 4) expr
        if not ifExpr.Else.IsEmpty then
            printfn "%s  Else" pad
            for expr in ifExpr.Else do
                printExpr (indent + 4) expr
    | StructExpression structDef ->
        printfn "%sStructDef \"%s\"" pad structDef.Name
        for (name, typ) in structDef.Fields do
            printfn "%s  Field \"%s\" : %A" pad name typ
    | StructConstructExpression construct ->
        printfn "%sStructConstruct \"%s\"" pad construct.TypeName
        for (name, value) in construct.Fields do
            printfn "%s  Field \"%s\"" pad name
            printExpr (indent + 4) value
    | ArrayExpression elements ->
        printfn $"{pad}Array"
        for element in elements do
            printExpr (indent + 2) element
    | FieldAccessExpression access ->
        printfn "%sFieldAccess \"%s\"" pad access.FieldName
        printExpr (indent + 2) access.Target
    | ModuleDeclaration (parts, body) ->
        printfn "%smod %s" pad (String.Join(".", parts))
        for bodyExpr in body do
            printExpr (indent + 2) bodyExpr
    | LibDeclaration parts ->
        printfn "%slib %s" pad (String.Join(".", parts))
    | NegateExpression inner ->
        printfn "%sNegate" pad
        printExpr (indent + 2) inner
    | UnaryExpression (operator, inner) ->
        printfn "%sUnary %A" pad operator
        printExpr (indent + 2) inner
    | ConversionExpression (target, inner) ->
        printfn "%sConvert to %s" pad (Types.typeName target)
        printExpr (indent + 2) inner
    | OpenDeclaration parts ->
        printfn "%sopen %s" pad (String.Join(".", parts))
    | ExternDeclaration details ->
        printfn "%sExtern \"%s\" = C \"%s\" : %A" pad details.Identifier details.Symbol details.ReturnType
        for param in details.Parameters do
            let (Types.Word word) = param.Name
            printfn "%s  Param \"%s\" : %A" pad word param.Type

let run (file: string) =
    match Compiler.readFile file with
    | Result.Error error -> AnsiConsole.MarkupLine $"[red]{Markup.Escape error}[/]"; 2
    | Ok source ->
        match Lexer.tokenise file source with
        | Result.Error error -> AnsiConsole.MarkupLine $"[red]Parse error: {Markup.Escape error}[/]"; 1
        | Ok rows ->
            match RowParser.parseFile rows emptyState with
            | Error error ->
                Compiler.formatError source error
                1
            | Ok (nodes, _) ->
                for node in nodes do
                    printExpr 0 node
                0
