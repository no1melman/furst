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

let private numberLiteral (location: SourceLocation) (token: TokenWithMetadata) (negate: bool) (number: NumberValue) : Result<ExpressionNode, CompileError> =
    match number with
    | IntValue (value, kind) -> checkedIntLiteral token (if negate then -value else value) kind
    | FloatValue (value, kind) -> checkedFloatLiteral token (if negate then -value else value) kind
    |> Result.map (LiteralExpression >> nodeAt location)

let private negateLiteral (minus: TokenWithMetadata) (inner: ExpressionNode) : Result<ExpressionNode, CompileError> =
    let location = span (tokenLocation minus) inner.Location
    match inner.Expr with
    | LiteralExpression (IntLiteral i) -> Ok (nodeAt location (LiteralExpression (IntLiteral -i)))
    | LiteralExpression (FloatLiteral f) -> Ok (nodeAt location (LiteralExpression (FloatLiteral -f)))
    | LiteralExpression (Float32Literal f) -> Ok (nodeAt location (LiteralExpression (Float32Literal -f)))
    | LiteralExpression (SizedIntLiteral (value, kind)) ->
        checkedIntLiteral minus -value kind |> Result.map (LiteralExpression >> nodeAt location)
    | _ -> Ok (nodeAt location (NegateExpression inner))

let private ofResult (rest: TokenWithMetadata list) (state: ParseState) (result: Result<'a, CompileError>) : ParseResult<'a> =
    match result with
    | Ok value -> POk (value, rest, state)
    | Error e -> PError e

let private isAtomStart (token: Tokens) =
    match token with
    | NumberLiteral _ | BooleanLiteral _ | CharacterLiteral _ | ByteStringLiteral _
    | Name _ | QualifiedName _ | Parameter _ | OpenParen | OpenBracket -> true
    | _ -> false

let private conversionCall (nameToken: TokenWithMetadata) (name: string) (args: ExpressionNode list) : Result<Expression, CompileError> option =
    match tryPrimitiveType name, args with
    | None, _ | Some String, _ | Some Unit, _ | _, [] -> None
    | Some Bool, _ ->
        Some (Error (errorAt nameToken "there is no conversion to bool; compare instead, e.g. x <> 0"))
    | Some target, [ arg ] -> Some (Ok (ConversionExpression (target, arg)))
    | Some _, _ ->
        Some (Error (errorAt nameToken $"conversion '{name}' takes exactly one argument, got {args.Length}"))

let private binary (left: ExpressionNode) (right: ExpressionNode) (expr: Expression) : ExpressionNode =
    nodeAt (span left.Location right.Location) expr

let private binaryLevel (operand: TParser<ExpressionNode>) (operators: (Tokens * Operator) list) : TParser<ExpressionNode> =
    let op : TParser<ExpressionNode -> ExpressionNode -> ExpressionNode> =
        fun tokens state ->
            match tokens with
            | t :: rest ->
                match operators |> List.tryFind (fun (token, _) -> token = t.Token) with
                | Some (_, operator) ->
                    POk ((fun l r -> binary l r (OperatorExpression { Left = l; Operator = operator; Right = r })), rest, state)
                | None -> PError (CompileError.Empty "not an operator at this level")
            | [] -> PError (CompileError.Empty "not an operator at this level")
    chainl1 operand op

let private userOperator : TParser<ExpressionNode -> ExpressionNode -> ExpressionNode> =
    fun toks st ->
        match toks with
        | t :: rest ->
            match t.Token with
            | OperatorUse opName ->
                POk ((fun l r -> binary l r (FunctionCallExpression { FunctionName = opName; TypeArgs = []; Arguments = [l; r] })), rest, st)
            | _ -> PError (CompileError.Empty "not a user op")
        | _ -> PError (CompileError.Empty "not a user op")

let private identifier (token: TokenWithMetadata) (name: string) : Result<ExpressionNode, CompileError> =
    match name with
    | Wildcard -> Error (errorAt token "'_' is a wildcard and cannot be used as a value")
    | _ -> Ok (nodeAt (tokenLocation token) (IdentifierExpression name))

/// `(expr).a.b`: a field suffix touching the closing paren
let private withFieldSuffix (target: ExpressionNode) (close: TokenWithMetadata) (tokens: TokenWithMetadata list) (state: ParseState) =
    match tokens with
    | suffix :: rest ->
        match suffix.Token, suffix.Line = close.Line, suffix.Column, close.Column with
        | FieldSuffix fields, true, Column suffixCol, Column closeCol when suffixCol = closeCol + 1L ->
            let location = span target.Location (tokenLocation suffix)
            let access = fields |> List.fold (fun t field -> nodeAt location (FieldAccessExpression { Target = t; FieldName = field })) target
            POk (access, rest, state)
        | _ -> POk (target, tokens, state)
    | [] -> POk (target, tokens, state)

/// The tokens of one item in `{ }` or `[ ]`, up to the `;` or closing bracket that ends it
let private splitItem (tokens: TokenWithMetadata list) : (TokenWithMetadata list * TokenWithMetadata list) option =
    let rec loop depth acc remaining =
        match remaining with
        | [] -> None
        | t :: rest ->
            match t.Token with
            | SemiColonTerminator | ClosedBrace | ClosedBracket when depth = 0 -> Some (List.rev acc, remaining)
            | OpenBrace | OpenBracket | OpenParen -> loop (depth + 1) (t :: acc) rest
            | ClosedBrace | ClosedBracket | ClosedParen -> loop (depth - 1) (t :: acc) rest
            | _ -> loop depth (t :: acc) rest
    loop 0 [] tokens

/// `if`/`elif`/`else` stay reserved so old-style code gets a pointer to `then`
let private notFurstSyntax (token: TokenWithMetadata) : CompileError option =
    match token.Token with
    | IfKeyword -> Some (errorAt token "'if' is not Furst syntax; write `cond then a | b`")
    | ElifKeyword -> Some (errorAt token "'elif' is not Furst syntax; continue the chain with `| cond then b`")
    | ElseKeyword -> Some (errorAt token "'else' is not Furst syntax; the false branch goes after `|`: `cond then a | b`")
    | _ -> None

/// Atom: literal, identifier, qualified name, or parenthesized expression
let rec pAtom : TParser<ExpressionNode> =
    fun tokens state ->
        match tokens with
        | t :: rest ->
            let leaf expr = POk (nodeAt (tokenLocation t) expr, rest, state)
            match t.Token with
            | NumberLiteral number -> numberLiteral (tokenLocation t) t false number |> ofResult rest state
            | BooleanLiteral b -> leaf (LiteralExpression (BoolLiteral b))
            | CharacterLiteral c -> leaf (LiteralExpression (CharLiteral c))
            | ByteStringLiteral bytes -> leaf (LiteralExpression (BytesLiteral bytes))
            | Name (Word n) ->
                match rest with
                | b :: _ when b.Token = OpenBrace -> pStructConstruct t n rest state
                | _ -> identifier t n |> ofResult rest state
            | QualifiedName parts ->
                let name = System.String.Join(".", parts)
                match rest with
                | b :: _ when b.Token = OpenBrace -> pStructConstruct t name rest state
                | _ -> leaf (IdentifierExpression name)
            | Parameter p -> identifier t p |> ofResult rest state
            | OpenParen ->
                let rec findClose depth acc remaining =
                    match remaining with
                    | [] -> None
                    | t :: rest ->
                        match t.Token with
                        | ClosedParen when depth = 0 -> Some (List.rev acc, t, rest)
                        | ClosedParen -> findClose (depth - 1) (t :: acc) rest
                        | OpenParen -> findClose (depth + 1) (t :: acc) rest
                        | _ -> findClose depth (t :: acc) rest
                match findClose 0 [] rest with
                | Some ([], close, afterClose) ->
                    POk (nodeAt (span (tokenLocation t) (tokenLocation close)) (LiteralExpression UnitLiteral), afterClose, state)
                | Some (inner, close, afterClose) ->
                    match pExprComplete inner state with
                    | POk (expr, _, state') ->
                        withFieldSuffix { expr with Location = span (tokenLocation t) (tokenLocation close) } close afterClose state'
                    | PError e -> PError e
                | None ->
                    PError (errorAt t "Unmatched parenthesis")
            | OpenBracket -> pArray t rest state
            | _ ->
                match notFurstSyntax t with
                | Some e -> PError e
                | None -> PError (errorAt t $"Expected expression, got {t.Token}")
        | [] -> PError (CompileError.Empty "Expected expression, got end of input")

/// `TypeName { field = expr; ... }` — fields separated by `;` (the lexer turns newlines inside braces into `;`)
and pStructConstruct (nameToken: TokenWithMetadata) (typeName: string) : TParser<ExpressionNode> =
    fun tokens state ->
        let errorAt (t: TokenWithMetadata) msg =
            PError { Message = msg; Line = t.Line; Column = t.Column; Length = t.Length }
        let openBrace = List.head tokens
        let rec fields acc remaining st =
            match remaining with
            | [] -> errorAt openBrace $"Expected '}}' to close '{typeName}' construction"
            | t :: rest when t.Token = SemiColonTerminator -> fields acc rest st
            | t :: rest when t.Token = ClosedBrace ->
                let location = span (tokenLocation nameToken) (tokenLocation t)
                POk (nodeAt location (StructConstructExpression { TypeName = typeName; Fields = List.rev acc }), rest, st)
            | t :: rest ->
                match t.Token, rest with
                | Name (Word fieldName), eq :: afterEq when eq.Token = Assignment ->
                    match splitItem afterEq with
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

/// `[a; b; c]`: elements separated by `;` (the lexer turns newlines inside brackets into `;`)
and pArray (openBracket: TokenWithMetadata) : TParser<ExpressionNode> =
    let rec elements acc remaining state =
        match remaining with
        | t :: rest when t.Token = SemiColonTerminator -> elements acc rest state
        | t :: rest when t.Token = ClosedBracket ->
            match acc with
            | [] -> PError (errorAt openBracket "an array needs at least one element")
            | _ ->
                let location = span (tokenLocation openBracket) (tokenLocation t)
                POk (nodeAt location (ArrayExpression (List.rev acc)), rest, state)
        | _ ->
            match splitItem remaining with
            | None -> PError (errorAt openBracket "Expected ']' to close this array")
            | Some (elementTokens, afterElement) ->
                match pExpr elementTokens state with
                | PError e -> PError e
                | POk (_, leftover :: _, _) ->
                    PError (errorAt leftover $"Expected ';' or newline between array elements, got {leftover.Token}")
                | POk (element, [], state') -> elements (element :: acc) afterElement state'
    elements []

/// An atom in a call. `xs[0]` would otherwise call `xs` with the array `[0]`
and pOperand : TParser<ExpressionNode> =
    fun tokens state ->
        match pAtom tokens state with
        | POk (node, t :: _, _) when t.Token = OpenBracket && t.Line = node.Location.EndLine && t.Column = node.Location.EndCol ->
            PError (errorAt t "`[ ]` doesn't index; use `Slice.itemOr fallback index slice`. To pass an array, put a space before `[`")
        | result -> result

/// Function application: atom followed by more atoms (tightest binding)
and pApp : TParser<ExpressionNode> =
    fun tokens state ->
        match pOperand tokens state with
        | PError e -> PError e
        | POk (first, rest, state') ->
            match first.Expr with
            | IdentifierExpression funcName ->
                let rec collectArgs acc toks st =
                    match toks with
                    | t :: _ when isAtomStart t.Token ->
                        match pOperand toks st with
                        | POk (arg, rest', st') -> collectArgs (arg :: acc) rest' st'
                        | PError e -> PError e
                    | _ -> POk (List.rev acc, toks, st)
                match collectArgs [] rest state' with
                | PError e -> PError e
                | POk (args, toks, st) ->
                    let location = span first.Location (List.tryLast args |> Option.defaultValue first).Location
                    match conversionCall tokens.Head funcName args with
                    | Some result -> result |> Result.map (nodeAt location) |> ofResult toks st
                    | None ->
                        match args with
                        | [] -> POk (first, toks, st)
                        | _ -> POk (nodeAt location (FunctionCallExpression { FunctionName = funcName; TypeArgs = []; Arguments = args }), toks, st)
            | _ -> POk (first, rest, state')

/// Prefix operators: `-` (folded into literals), `not`, `~~~`
and pUnary : TParser<ExpressionNode> =
    fun tokens state ->
        let unary wrap rest =
            match pUnary rest state with
            | POk (inner, rest', state') -> wrap inner |> ofResult rest' state'
            | PError e -> PError e
        let prefix (operator: TokenWithMetadata) (build: ExpressionNode -> Expression) (inner: ExpressionNode) =
            Ok (nodeAt (span (tokenLocation operator) inner.Location) (build inner))
        match tokens with
        | t :: n :: rest when t.Token = Subtraction && (match n.Token with NumberLiteral _ -> true | _ -> false) ->
            match n.Token with
            | NumberLiteral number -> numberLiteral (span (tokenLocation t) (tokenLocation n)) n true number |> ofResult rest state
            | _ -> PError (errorAt n "Expected number")
        | t :: rest when t.Token = Subtraction -> unary (negateLiteral t) rest
        | t :: rest when t.Token = NotKeyword -> unary (prefix t (fun inner -> UnaryExpression (Not, inner))) rest
        | t :: rest when t.Token = TildeTildeTilde -> unary (prefix t (fun inner -> UnaryExpression (BitwiseNot, inner))) rest
        | _ -> pApp tokens state

and pMul : TParser<ExpressionNode> =
    fun tokens state ->
        binaryLevel pUnary [ Tokens.Multiply, Operator.Multiply; Slash, Divide; Percent, Remainder ] tokens state

and pAdd : TParser<ExpressionNode> =
    fun tokens state ->
        binaryLevel pMul [ Addition, Add; Subtraction, Subtract ] tokens state

and pShift : TParser<ExpressionNode> =
    fun tokens state ->
        binaryLevel pAdd [ LessLessLess, ShiftLeft; GreaterGreaterGreater, ShiftRight ] tokens state

and pBitAnd : TParser<ExpressionNode> =
    fun tokens state ->
        binaryLevel pShift [ AmpAmpAmp, BitwiseAnd ] tokens state

and pBitOr : TParser<ExpressionNode> =
    fun tokens state ->
        binaryLevel pBitAnd [ BarBarBar, BitwiseOr; HatHatHat, BitwiseXor ] tokens state

/// `=` in expression position is equality; binding `=` is consumed by the let parser
and pCompare : TParser<ExpressionNode> =
    fun tokens state ->
        binaryLevel pBitOr [
            Assignment, Equal
            LessGreater, NotEqual
            LessThan, Less
            GreaterThan, Greater
            LessEqual, LessOrEqual
            GreaterEqual, GreaterOrEqual
        ] tokens state

and pAnd : TParser<ExpressionNode> =
    fun tokens state ->
        binaryLevel pCompare [ AmpAmp, LogicalAnd ] tokens state

and pOr : TParser<ExpressionNode> =
    fun tokens state ->
        binaryLevel pAnd [ BarBar, LogicalOr ] tokens state

/// User-defined infix operators (lowest precedence, left-associative)
and pUserOp : TParser<ExpressionNode> =
    fun tokens state -> chainl1 pOr userOperator tokens state

/// `cond then a | b`: below every operator; the false branch takes everything to its right
and pThen : TParser<ExpressionNode> =
    fun tokens state ->
        let branch (condition: ExpressionNode) (thenExpr: ExpressionNode) (elseBody: ExpressionNode list) =
            let last = List.tryLast elseBody |> Option.defaultValue thenExpr
            nodeAt (span condition.Location last.Location) (IfExpression { Condition = condition; Then = [ thenExpr ]; Else = elseBody })
        match pUserOp tokens state with
        | POk (condition, t :: afterThen, state') when t.Token = ThenKeyword ->
            match pUserOp afterThen state' with
            | PError e -> PError e
            | POk (_, n :: _, _) when n.Token = ThenKeyword ->
                PError (errorAt n "a 'then' inside a branch needs parentheses or its own indented block")
            | POk (thenExpr, b :: afterBar, state'') when b.Token = Pipe ->
                match pThen afterBar state'' with
                | POk (elseExpr, rest, st) -> POk (branch condition thenExpr [ elseExpr ], rest, st)
                | PError e -> PError e
            | POk (thenExpr, rest, state'') -> POk (branch condition thenExpr [], rest, state'')
        | result -> result

/// Top-level expression parser
and pExpr : TParser<ExpressionNode> = fun tokens state -> pThen tokens state

/// Expression that must consume every token
and pExprComplete : TParser<ExpressionNode> =
    fun tokens state ->
        match pExpr tokens state with
        | POk (expr, [], state') -> POk (expr, [], state')
        | POk (_, t :: _, _) -> PError (notFurstSyntax t |> Option.defaultValue (errorAt t $"Unexpected {t.Token} in expression"))
        | PError e -> PError e
