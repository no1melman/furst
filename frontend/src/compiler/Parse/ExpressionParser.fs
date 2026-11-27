module ExpressionParser

open Types
open Ast
open TokenCombinators

let private errorAt (token: TokenWithMetadata) (message: string) : CompileError =
    { Message = message; Line = token.Line; Column = token.Column; Length = token.Length }

let private checkedIntLiteral (token: TokenWithMetadata) (value: bigint) (kind: TypeDefinitions) : Result<LiteralValue, CompileError> =
    match integerRange kind with
    | Some (low, high) when value < low || value > high ->
        Error (errorAt token $"literal {value} is out of range for {typeName kind} ({low} to {high})")
    | _ when kind = I32 -> Ok (IntLiteral (int value))
    | _ -> Ok (SizedIntLiteral (value, kind))

let private checkedFloatLiteral (token: TokenWithMetadata) (value: float) (kind: TypeDefinitions) : Result<LiteralValue, CompileError> =
    match kind with
    | Float when System.Single.IsInfinity (float32 value) ->
        Error (errorAt token $"literal {value} is out of range for float")
    | Float -> Ok (Float32Literal (float32 value))
    | _ when System.Double.IsInfinity value ->
        Error (errorAt token "literal is out of range for double")
    | _ -> Ok (FloatLiteral value)

let private numberLiteral (token: TokenWithMetadata) (negate: bool) (number: NumberValue) : Result<Expression, CompileError> =
    match number with
    | IntValue (value, kind) -> checkedIntLiteral token (if negate then -value else value) kind
    | FloatValue (value, kind) -> checkedFloatLiteral token (if negate then -value else value) kind
    |> Result.map LiteralExpression

let private negateLiteral (token: TokenWithMetadata) (expr: Expression) : Result<Expression, CompileError> =
    match expr with
    | LiteralExpression (IntLiteral i) -> Ok (LiteralExpression (IntLiteral -i))
    | LiteralExpression (FloatLiteral f) -> Ok (LiteralExpression (FloatLiteral -f))
    | LiteralExpression (Float32Literal f) -> Ok (LiteralExpression (Float32Literal -f))
    | LiteralExpression (SizedIntLiteral (value, kind)) ->
        checkedIntLiteral token -value kind |> Result.map LiteralExpression
    | other -> Ok (NegateExpression other)

let private ofResult (rest: TokenWithMetadata list) (state: ParseState) (result: Result<'a, CompileError>) : ParseResult<'a> =
    match result with
    | Ok value -> POk (value, rest, state)
    | Error e -> PError e

let private isAtomStart (token: Tokens) =
    match token with
    | NumberLiteral _ | BooleanLiteral _ | CharacterLiteral _
    | Name _ | QualifiedName _ | Parameter _ | OpenParen -> true
    | _ -> false

let private conversionCall (nameToken: TokenWithMetadata) (name: string) (args: Expression list) : Result<Expression, CompileError> option =
    match tryPrimitiveType name, args with
    | None, _ | Some String, _ | _, [] -> None
    | Some Bool, _ ->
        Some (Error (errorAt nameToken "there is no conversion to bool; compare instead, e.g. x <> 0"))
    | Some target, [ arg ] -> Some (Ok (ConversionExpression (target, arg)))
    | Some _, _ ->
        Some (Error (errorAt nameToken $"conversion '{name}' takes exactly one argument, got {args.Length}"))

let private binaryLevel (operand: TParser<Expression>) (operators: (Tokens * Operator) list) : TParser<Expression> =
    let op : TParser<Expression -> Expression -> Expression> =
        fun tokens state ->
            match tokens with
            | t :: rest ->
                match operators |> List.tryFind (fun (token, _) -> token = t.Token) with
                | Some (_, operator) ->
                    POk ((fun l r -> OperatorExpression { Left = l; Operator = operator; Right = r }), rest, state)
                | None -> PError (CompileError.Empty "not an operator at this level")
            | [] -> PError (CompileError.Empty "not an operator at this level")
    chainl1 operand op

let private userOperator : TParser<Expression -> Expression -> Expression> =
    fun toks st ->
        match toks with
        | t :: rest ->
            match t.Token with
            | OperatorUse opName ->
                POk ((fun l r -> FunctionCallExpression { FunctionName = opName; Arguments = [l; r] }), rest, st)
            | _ -> PError (CompileError.Empty "not a user op")
        | _ -> PError (CompileError.Empty "not a user op")

/// Atom: literal, identifier, qualified name, or parenthesized expression
let rec pAtom : TParser<Expression> =
    fun tokens state ->
        match tokens with
        | t :: rest ->
            match t.Token with
            | NumberLiteral number -> numberLiteral t false number |> ofResult rest state
            | BooleanLiteral b -> POk (LiteralExpression (BoolLiteral b), rest, state)
            | CharacterLiteral c -> POk (LiteralExpression (CharLiteral c), rest, state)
            | Name (Word n) -> POk (IdentifierExpression n, rest, state)
            | QualifiedName parts -> POk (IdentifierExpression (System.String.Join(".", parts)), rest, state)
            | Parameter p -> POk (IdentifierExpression p, rest, state)
            | OpenParen ->
                // parenthesized expression: consume tokens until matching ClosedParen
                let rec findClose depth acc remaining =
                    match remaining with
                    | [] -> None
                    | t :: rest ->
                        match t.Token with
                        | ClosedParen when depth = 0 -> Some (List.rev acc, rest)
                        | ClosedParen -> findClose (depth - 1) (t :: acc) rest
                        | OpenParen -> findClose (depth + 1) (t :: acc) rest
                        | _ -> findClose depth (t :: acc) rest
                match findClose 0 [] rest with
                | Some (inner, afterClose) ->
                    match pExprComplete inner state with
                    | POk (expr, _, state') -> POk (expr, afterClose, state')
                    | PError e -> PError e
                | None ->
                    PError (errorAt t "Unmatched parenthesis")
            | _ -> PError (errorAt t $"Expected expression, got {t.Token}")
        | [] -> PError (CompileError.Empty "Expected expression, got end of input")

/// Function application: atom followed by more atoms (tightest binding)
and pApp : TParser<Expression> =
    fun tokens state ->
        match pAtom tokens state with
        | PError e -> PError e
        | POk (first, rest, state') ->
            match first with
            | IdentifierExpression funcName ->
                let rec collectArgs acc toks st =
                    match toks with
                    | t :: _ when isAtomStart t.Token ->
                        match pAtom toks st with
                        | POk (arg, rest', st') -> collectArgs (arg :: acc) rest' st'
                        | PError e -> PError e
                    | _ -> POk (List.rev acc, toks, st)
                match collectArgs [] rest state' with
                | PError e -> PError e
                | POk (args, toks, st) ->
                    match conversionCall tokens.Head funcName args with
                    | Some result -> result |> ofResult toks st
                    | None ->
                        match args with
                        | [] -> POk (first, toks, st)
                        | _ -> POk (FunctionCallExpression { FunctionName = funcName; Arguments = args }, toks, st)
            | _ -> POk (first, rest, state')

/// Prefix operators: `-` (folded into literals), `not`, `~~~`
and pUnary : TParser<Expression> =
    fun tokens state ->
        let unary wrap rest =
            match pUnary rest state with
            | POk (inner, rest', state') -> wrap inner |> ofResult rest' state'
            | PError e -> PError e
        match tokens with
        | t :: n :: rest when t.Token = Subtraction && (match n.Token with NumberLiteral _ -> true | _ -> false) ->
            match n.Token with
            | NumberLiteral number -> numberLiteral n true number |> ofResult rest state
            | _ -> PError (errorAt n "Expected number")
        | t :: rest when t.Token = Subtraction -> unary (negateLiteral t) rest
        | t :: rest when t.Token = NotKeyword -> unary (fun inner -> Ok (UnaryExpression (Not, inner))) rest
        | t :: rest when t.Token = TildeTildeTilde -> unary (fun inner -> Ok (UnaryExpression (BitwiseNot, inner))) rest
        | _ -> pApp tokens state

and pMul : TParser<Expression> =
    fun tokens state ->
        binaryLevel pUnary [ Tokens.Multiply, Operator.Multiply; Slash, Divide; Percent, Remainder ] tokens state

and pAdd : TParser<Expression> =
    fun tokens state ->
        binaryLevel pMul [ Addition, Add; Subtraction, Subtract ] tokens state

and pShift : TParser<Expression> =
    fun tokens state ->
        binaryLevel pAdd [ LessLessLess, ShiftLeft; GreaterGreaterGreater, ShiftRight ] tokens state

and pBitAnd : TParser<Expression> =
    fun tokens state ->
        binaryLevel pShift [ AmpAmpAmp, BitwiseAnd ] tokens state

and pBitOr : TParser<Expression> =
    fun tokens state ->
        binaryLevel pBitAnd [ BarBarBar, BitwiseOr; HatHatHat, BitwiseXor ] tokens state

/// `=` in expression position is equality; binding `=` is consumed by the let parser
and pCompare : TParser<Expression> =
    fun tokens state ->
        binaryLevel pBitOr [
            Assignment, Equal
            LessGreater, NotEqual
            LessThan, Less
            GreaterThan, Greater
            LessEqual, LessOrEqual
            GreaterEqual, GreaterOrEqual
        ] tokens state

and pAnd : TParser<Expression> =
    fun tokens state ->
        binaryLevel pCompare [ AmpAmp, LogicalAnd ] tokens state

and pOr : TParser<Expression> =
    fun tokens state ->
        binaryLevel pAnd [ BarBar, LogicalOr ] tokens state

/// User-defined infix operators (lowest precedence, left-associative)
and pUserOp : TParser<Expression> =
    fun tokens state -> chainl1 pOr userOperator tokens state

/// Top-level expression parser
and pExpr : TParser<Expression> = fun tokens state -> pUserOp tokens state

/// Expression that must consume every token
and pExprComplete : TParser<Expression> =
    fun tokens state ->
        match pExpr tokens state with
        | POk (expr, [], state') -> POk (expr, [], state')
        | POk (_, t :: _, _) -> PError (errorAt t $"Unexpected {t.Token} in expression")
        | PError e -> PError e
