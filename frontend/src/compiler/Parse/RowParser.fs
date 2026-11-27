module RowParser

open Types
open Ast
open TokenCombinators
open ExpressionParser
open StatementParser

// --- Helpers ---

let private tokenLocation (token: TokenWithMetadata) : SourceLocation =
    let (Column startCol) = token.Column
    let (TokenLength len) = token.Length
    { StartLine = token.Line; StartCol = token.Column
      EndLine = token.Line; EndCol = Column (startCol + int64 len) }

let private tokensLocation (tokens: TokenWithMetadata list) : SourceLocation =
    match tokens with
    | [] -> { StartLine = Line 0L; StartCol = Column 0L; EndLine = Line 0L; EndCol = Column 0L }
    | _ ->
        let first = tokens.Head
        let last = tokens |> List.last
        let (Column lastCol) = last.Column
        let (TokenLength lastLen) = last.Length
        { StartLine = first.Line; StartCol = first.Column
          EndLine = last.Line; EndCol = Column (lastCol + int64 lastLen) }

let rec private rowLocation (row: Row) : SourceLocation =
    match row.Body with
    | [] -> tokensLocation row.Expressions
    | bodyRows ->
        let firstToken = row.Expressions |> List.tryHead
        let lastBodyRow = bodyRows |> List.last
        let endLoc = rowLocation lastBodyRow
        match firstToken with
        | Some first ->
            { StartLine = first.Line; StartCol = first.Column
              EndLine = endLoc.EndLine; EndCol = endLoc.EndCol }
        | None -> endLoc

/// Run a TParser against a row's token list
let runOnRow (parser: TParser<'a>) (row: Row) (state: ParseState) : ParseResult<'a> =
    parser row.Expressions state

// --- Row-level dispatch ---

let rec parseRow (row: Row) (state: ParseState) : Result<ExpressionNode * ParseState, CompileError> =
    let tokens = row.Expressions |> List.map _.Token
    let loc = rowLocation row
    match tokens with
    | Lib :: _ ->
        match runOnRow pLibDecl row state with
        | POk (parts, _, state') -> Ok ({ Expr = LibDeclaration parts; Location = loc }, state')
        | PError e -> Error e
    | Mod :: _ ->
        parseMod row state
    | Open :: _ ->
        match runOnRow pOpenDecl row state with
        | POk (parts, _, state') -> Ok ({ Expr = OpenDeclaration parts; Location = loc }, state')
        | PError e -> Error e
    | Tokens.Private :: Let :: _ ->
        parseLetOrFunc row state Visibility.Private
    | Let :: _ ->
        parseLetOrFunc row state Visibility.Public
    | Struct :: _ ->
        parseStructChain row state
    | _ ->
        // expression row
        match runOnRow pExprComplete row state with
        | POk (expr, _, state') -> Ok ({ Expr = expr; Location = loc }, state')
        | PError e -> Error e

and parseLetOrFunc (row: Row) (state: ParseState) (visibility: Visibility) : Result<ExpressionNode * ParseState, CompileError> =
    let loc = rowLocation row
    let exprTokens =
        match row.Expressions |> List.map _.Token with
        | Tokens.Private :: _ -> row.Expressions |> List.tail
        | _ -> row.Expressions
    let recursion, afterLet =
        match exprTokens with
        | letTok :: recTok :: rest when letTok.Token = Let && recTok.Token = RecKeyword -> Recursive, rest
        | andTok :: rest when andTok.Token = AndKeyword -> AndRecursive, rest
        | _ :: rest -> NonRecursive, rest
        | [] -> NonRecursive, []
    // get name (either regular Name or OperatorName from lexer)
    match afterLet with
    | nameToken :: rest ->
        let name =
            match nameToken.Token with
            | Name (Word n) -> Some n
            | OperatorName n -> Some n
            | _ -> None
        match name with
        | None ->
            Error { Message = $"Expected name after let, got {nameToken.Token}"
                    Line = nameToken.Line; Column = nameToken.Column; Length = nameToken.Length }
        | Some funcName ->
            // let binding vs function: if `=` (optionally after `: type`) is immediately after name,
            // it's a let binding. if there are params before `=`, it's a function definition.
            let letBinding =
                match rest with
                | t :: _ when t.Token = Assignment -> Some (Inferred, rest)
                | colon :: typeTok :: (eq :: _ as afterType) when colon.Token = TypeIdentifier && eq.Token = Assignment ->
                    match typeTok.Token with
                    | TypeDefinition td -> Some (td, afterType)
                    | _ -> None
                | _ -> None
            match letBinding with
            | Some _ when recursion <> NonRecursive ->
                Error { Message = $"'{funcName}' is not a function; only functions can be recursive ('let rec' / 'and')"
                        Line = nameToken.Line; Column = nameToken.Column; Length = nameToken.Length }
            | Some (annotation, rest) ->
                let valueTokens = rest |> List.tail  // skip the `=`
                if valueTokens.IsEmpty && row.Body.IsEmpty then
                    let assignTok = rest.Head
                    Error { Message = $"Expected value after '=' in let binding for '{funcName}'"
                            Line = assignTok.Line; Column = assignTok.Column; Length = assignTok.Length }
                else
                    // value is either inline tokens, body rows, or both
                    let inlineExpr =
                        if valueTokens.IsEmpty then Ok None
                        else
                            match pExprComplete valueTokens state with
                            | POk (expr, _, _) -> Ok (Some expr)
                            | PError e -> Error e
                    let bodyExpr =
                        if row.Body.IsEmpty then Ok None
                        else parseBody row.Body state |> Result.map (fst >> List.tryLast)
                    match inlineExpr, bodyExpr with
                    | Error e, _ | _, Error e -> Error e
                    | Ok None, Ok None ->
                        let assignTok = rest.Head
                        Error { Message = $"Expected value in let binding for '{funcName}'"
                                Line = assignTok.Line; Column = assignTok.Column; Length = assignTok.Length }
                    | Ok inlineValue, Ok bodyValue ->
                        let valExpr = match inlineValue with Some e -> e | None -> bodyValue.Value
                        let state' =
                            match registerSymbol funcName 0 [] state with
                            | POk ((), _, s) -> s
                            | _ -> state
                        Ok ({ Expr = LetBindingExpression { Name = funcName; Type = annotation; Value = valExpr }
                              Location = loc }, state')
            | None ->
                // function definition — tokens before `=` are parameters
                parseFunctionDef funcName rest row.Body visibility recursion loc state
    | [] ->
        Error (CompileError.Empty "Expected name after let")

and parseFunctionDef (name: string) (afterName: TokenWithMetadata list) (bodyRows: Row list)
                     (visibility: Visibility) (recursion: Recursion) (loc: SourceLocation) (state: ParseState)
                     : Result<ExpressionNode * ParseState, CompileError> =
    let beforeAssign = afterName |> List.takeWhile (fun t -> t.Token <> Assignment)
    let inlineBody =
        match afterName |> List.skipWhile (fun t -> t.Token <> Assignment) with
        | _ :: tokens -> tokens
        | [] -> []
    match (pParams .>>. optional (expect TypeIdentifier >>. expectType)) beforeAssign state with
    | PError e -> Error e
    | POk ((parameters, returnType), _, state') ->
        let body =
            match inlineBody, bodyRows with
            | [], _ -> parseBody bodyRows state'
            | tokens, [] ->
                match pExprComplete tokens state' with
                | POk (expr, _, st) -> Ok ([ expr ], st)
                | PError e -> Error e
            | t :: _, _ ->
                Error { Message = $"'{name}' has both an inline body and an indented body"
                        Line = t.Line; Column = t.Column; Length = t.Length }
        match body with
        | Error e -> Error e
        | Ok (bodyExprs, state'') ->
            let paramCount = parameters.Length
            let state''' =
                match registerSymbol name paramCount [] state'' with
                | POk ((), _, s) -> s
                | _ -> state''
            let details = {
                Identifier = name
                Type = defaultArg returnType Inferred
                Parameters = parameters
                Body = BodyExpression bodyExprs
                Visibility = visibility
                Recursion = recursion
            }
            Ok ({ Expr = FunctionDefinitionExpression (FunctionDefinition details); Location = loc }, state''')

and parseMod (row: Row) (state: ParseState) : Result<ExpressionNode * ParseState, CompileError> =
    let loc = rowLocation row
    match runOnRow (expect Mod >>. expectNameOrQualifiedParts) row state with
    | PError e -> Error e
    | POk (parts, _, state') ->
        match row.Body with
        | [] -> Ok ({ Expr = ModuleDeclaration (parts, []); Location = loc }, state')
        | body ->
            match parseModBody body state' with
            | Error e -> Error e
            | Ok (bodyExprs, state'') ->
                Ok ({ Expr = ModuleDeclaration (parts, bodyExprs); Location = loc }, state'')

and parseModBody (bodyRows: Row list) (state: ParseState) : Result<Expression list * ParseState, CompileError> =
    match parseRows bodyRows state with
    | Error e -> Error e
    | Ok (nodes, st) ->
        let misplaced =
            nodes |> List.tryPick (fun node ->
                match node.Expr with
                | ModuleDeclaration _ -> Some ("Nested mod declarations are not allowed", node)
                | LibDeclaration _ -> Some ("lib declarations are not allowed inside mod", node)
                | _ -> None)
        match misplaced with
        | Some (message, node) ->
            Error { Message = message; Line = node.Location.StartLine; Column = node.Location.StartCol; Length = TokenLength 0 }
        | None -> Ok (nodes |> List.map _.Expr, st)

and parseStructChain (row: Row) (state: ParseState) : Result<ExpressionNode * ParseState, CompileError> =
    let loc = rowLocation row
    // parse: struct Name { fields }
    let tokens = row.Expressions
    match runOnRow (expect Struct >>. expectName) row state with
    | PError e -> Error e
    | POk (name, afterName, state') ->
        // register type before parsing body (allows self-referential structs)
        let state' =
            match registerType name [] state' with
            | POk ((), _, s) -> s
            | _ -> state'
        match pStructBody afterName state' with
        | PError e -> Error e
        | POk (fields, _, state'') ->
            Ok ({ Expr = StructExpression { Name = name; Fields = fields }; Location = loc }, state'')

and parseBody (bodyRows: Row list) (state: ParseState) : Result<Expression list * ParseState, CompileError> =
    parseRows bodyRows state |> Result.map (fun (nodes, st) -> nodes |> List.map _.Expr, st)

/// Sibling rows: groups `if` rows with their `elif`/`else` rows and `let rec` rows with their `and` rows
and parseRows (rows: Row list) (state: ParseState) : Result<ExpressionNode list * ParseState, CompileError> =
    let rec loop (acc: ExpressionNode list) rows st =
        match rows with
        | [] -> Ok (List.rev acc, st)
        | r :: rest ->
            let next result =
                match result with
                | Error e -> Error e
                | Ok (node, rest', st') -> loop (node :: acc) rest' st'
            match r.Expressions with
            | t :: afterIf when t.Token = IfKeyword ->
                parseIfChain r afterIf rest st
                |> Result.map (fun (expr, rest', st') -> { Expr = expr; Location = rowLocation r }, rest', st')
                |> next
            | t :: _ when t.Token = ElseKeyword || t.Token = ElifKeyword ->
                Error (rowError t (if t.Token = ElseKeyword then "'else' without a matching 'if'" else "'elif' without a matching 'if'"))
            | t :: _ when t.Token = AndKeyword ->
                match acc with
                | { Expr = FunctionDefinitionExpression (FunctionDefinition previous) } :: _ when previous.Recursion <> NonRecursive ->
                    parseLetOrFunc r st previous.Visibility |> Result.map (fun (node, st') -> node, rest, st') |> next
                | _ -> Error (rowError t "'and' must follow a 'let rec' function")
            | _ -> parseRow r st |> Result.map (fun (node, st') -> node, rest, st') |> next
    loop [] rows state

and private rowError (token: TokenWithMetadata) (message: string) : CompileError =
    { Message = message; Line = token.Line; Column = token.Column; Length = token.Length }

/// `if`/`elif` row (tokens after the keyword) plus any following `elif`/`else` rows
and private parseIfChain (row: Row) (afterKeyword: TokenWithMetadata list) (following: Row list) (state: ParseState)
    : Result<Expression * Row list * ParseState, CompileError> =
    let rec attach (elseBody: Expression list) (expr: Expression) : Expression option =
        match expr with
        | IfExpression ({ Else = [] } as ifExpr) -> Some (IfExpression { ifExpr with Else = elseBody })
        | IfExpression ({ Else = [ inner ] } as ifExpr) ->
            attach elseBody inner |> Option.map (fun attached -> IfExpression { ifExpr with Else = [ attached ] })
        | _ -> None
    let withElse (keyword: TokenWithMetadata) (expr: Expression) (elseBody: Expression list, rest: Row list, st: ParseState) =
        match attach elseBody expr with
        | Some attached -> Ok (attached, rest, st)
        | None -> Error (rowError keyword "this 'if' already has an 'else' branch")
    let header =
        match row.Body with
        | [] ->
            match pIf afterKeyword state with
            | POk (expr, [], st) -> Ok (expr, st)
            | POk (_, t :: _, _) -> Error (rowError t $"Unexpected {t.Token} in expression")
            | PError e -> Error e
        | body ->
            match pIfCondition afterKeyword state with
            | PError e -> Error e
            | POk (_, t :: _, _) ->
                Error (rowError t "a 'then' branch is either on the same line or an indented block, not both")
            | POk (condition, [], st) ->
                parseBody body st
                |> Result.map (fun (thenBody, st') -> IfExpression { Condition = condition; Then = thenBody; Else = [] }, st')
    match header with
    | Error e -> Error e
    | Ok (expr, st) ->
        match following with
        | r :: rest ->
            match r.Expressions with
            | t :: afterElif when t.Token = ElifKeyword ->
                parseIfChain r afterElif rest st
                |> Result.bind (fun (elifExpr, rest', st') -> withElse t expr ([ elifExpr ], rest', st'))
            | t :: i :: afterIf when t.Token = ElseKeyword && i.Token = IfKeyword ->
                parseIfChain r afterIf rest st
                |> Result.bind (fun (elifExpr, rest', st') -> withElse t expr ([ elifExpr ], rest', st'))
            | [ t ] when t.Token = ElseKeyword ->
                match r.Body with
                | [] -> Error (rowError t "Expected an expression after 'else'")
                | body -> parseBody body st |> Result.bind (fun (elseBody, st') -> withElse t expr (elseBody, rest, st'))
            | t :: inlineElse when t.Token = ElseKeyword ->
                match r.Body, pExprComplete inlineElse st with
                | _ :: _, _ -> Error (rowError t "an 'else' branch is either on the same line or an indented block, not both")
                | [], PError e -> Error e
                | [], POk (elseExpr, _, st') -> withElse t expr ([ elseExpr ], rest, st')
            | _ -> Ok (expr, following, st)
        | [] -> Ok (expr, [], st)

// --- Entry point ---

/// Parse a list of top-level rows into expression nodes, threading state
let parseFile (rows: Row list) (state: ParseState) : Result<ExpressionNode list * ParseState, CompileError> =
    parseRows rows state
