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
    | None, _ | Some String, _ | Some Unit, _ | _, [] -> None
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
            | Name (Word n) ->
                match rest with
                | b :: _ when b.Token = OpenBrace -> pStructConstruct n rest state
                | _ -> POk (IdentifierExpression n, rest, state)
            | QualifiedName parts ->
                let name = System.String.Join(".", parts)
                match rest with
                | b :: _ when b.Token = OpenBrace -> pStructConstruct name rest state
                | _ -> POk (IdentifierExpression name, rest, state)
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
                | Some ([], afterClose) -> POk (LiteralExpression UnitLiteral, afterClose, state)
                | Some (inner, afterClose) ->
                    match pExprComplete inner state with
                    | POk (expr, _, state') -> POk (expr, afterClose, state')
                    | PError e -> PError e
                | None ->
                    PError (errorAt t "Unmatched parenthesis")
            | IfKeyword -> pIf rest state
            | _ -> PError (errorAt t $"Expected expression, got {t.Token}")
        | [] -> PError (CompileError.Empty "Expected expression, got end of input")

/// Condition and `then` of an `if`/`elif`, returning the condition and the tokens after `then`
and pIfCondition : TParser<Expression> =
    fun tokens state ->
        match pExpr tokens state with
        | PError e -> PError e
        | POk (condition, t :: rest, state') when t.Token = ThenKeyword -> POk (condition, rest, state')
        | POk (_, t :: _, _) -> PError (errorAt t $"Expected 'then' after the 'if' condition, got {t.Token}")
        | POk (_, [], _) -> PError (CompileError.Empty "Expected 'then' after the 'if' condition")

/// Single-line `if c then a [elif c then b] [else d]`, starting after the `if`
and pIf : TParser<Expression> =
    fun tokens state ->
        match pIfCondition tokens state with
        | PError e -> PError e
        | POk (condition, afterThen, state') ->
            match pExpr afterThen state' with
            | PError e -> PError e
            | POk (thenExpr, rest, state'') ->
                let build elseBody = IfExpression { Condition = condition; Then = [ thenExpr ]; Else = elseBody }
                match rest with
                | t :: afterElse when t.Token = ElseKeyword ->
                    match pExpr afterElse state'' with
                    | POk (elseExpr, rest', st) -> POk (build [ elseExpr ], rest', st)
                    | PError e -> PError e
                | t :: afterElif when t.Token = ElifKeyword ->
                    match pIf afterElif state'' with
                    | POk (elifExpr, rest', st) -> POk (build [ elifExpr ], rest', st)
                    | PError e -> PError e
                | _ -> POk (build [], rest, state'')

/// `TypeName { field = expr; ... }` — fields separated by `;` (the lexer turns newlines inside braces into `;`)
and pStructConstruct (typeName: string) : TParser<Expression> =
    fun tokens state ->
        let errorAt (t: TokenWithMetadata) msg =
            PError { Message = msg; Line = t.Line; Column = t.Column; Length = t.Length }
        let openBrace = List.head tokens
        let rec splitValue depth acc remaining =
            match remaining with
            | [] -> None
            | t :: rest ->
                match t.Token with
                | SemiColonTerminator | ClosedBrace when depth = 0 -> Some (List.rev acc, remaining)
                | OpenBrace | OpenParen -> splitValue (depth + 1) (t :: acc) rest
                | ClosedBrace | ClosedParen -> splitValue (depth - 1) (t :: acc) rest
                | _ -> splitValue depth (t :: acc) rest
        let rec fields acc remaining st =
            match remaining with
            | [] -> errorAt openBrace $"Expected '}}' to close '{typeName}' construction"
            | t :: rest when t.Token = SemiColonTerminator -> fields acc rest st
            | t :: rest when t.Token = ClosedBrace ->
                POk (StructConstructExpression { TypeName = typeName; Fields = List.rev acc }, rest, st)
            | t :: rest ->
                match t.Token, rest with
                | Name (Word fieldName), eq :: afterEq when eq.Token = Assignment ->
                    match splitValue 0 [] afterEq with
                    | None -> errorAt openBrace $"Expected '}}' to close '{typeName}' construction"
                    | Some ([], _) -> errorAt eq $"Expected value for field '{fieldName}'"
                    | Some (valueTokens, afterValue) ->
                        match pExpr valueTokens st with
                        | PError e -> PError e
                        | POk (_, leftover :: _, _) ->
                            errorAt leftover $"Expected ';' or newline between fields of '{typeName}', got {leftover.Token}"
                        | POk (value, [], st') -> fields ((fieldName, value) :: acc) afterValue st'
                | Name (Word fieldName), _ -> errorAt t $"Expected '=' after field '{fieldName}'"
                | other, _ -> errorAt t $"Expected field name in '{typeName}' construction, got {other}"
        fields [] (List.tail tokens) state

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
