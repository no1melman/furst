module RowParser

open Types
open Ast
open TokenCombinators
open ExpressionParser
open StatementParser

// --- Helpers ---

let rec private rowLocation (row: Row) : SourceLocation =
    match row.Body, row.Expressions with
    | [], tokens -> tokensLocation tokens
    | bodyRows, first :: _ -> span (tokenLocation first) (rowLocation (List.last bodyRows))
    | bodyRows, [] -> rowLocation (List.last bodyRows)

/// Run a TParser against a row's token list
let runOnRow (parser: TParser<'a>) (row: Row) (state: ParseState) : ParseResult<'a> =
    parser row.Expressions state

let private strayIndentedRow (row: Row) : TokenWithMetadata option =
    match row.Expressions |> List.map _.Token with
    | Mod :: _ | Let :: _ | Tokens.Private :: Let :: _ -> None
    | _ -> row.Body |> List.tryPick (fun bodyRow -> List.tryHead bodyRow.Expressions)

// --- Row-level dispatch ---

let rec parseRow (row: Row) (state: ParseState) : Result<ExpressionNode * ParseState, CompileError> =
    match strayIndentedRow row with
    | Some token -> Error (rowError token "unexpected indented row; only `let` and `mod` rows open a block")
    | None -> parseRowHead row state

and private parseRowHead (row: Row) (state: ParseState) : Result<ExpressionNode * ParseState, CompileError> =
    let tokens = row.Expressions |> List.map _.Token
    let loc = rowLocation row
    match tokens with
    | Lib :: _ ->
        match runOnRow pLibDecl row state with
        | POk (parts, _, state') -> Ok (nodeAt loc (LibDeclaration parts), state')
        | PError e -> Error e
    | Mod :: _ ->
        parseMod row state
    | Open :: _ ->
        match runOnRow pOpenDecl row state with
        | POk (parts, _, state') -> Ok (nodeAt loc (OpenDeclaration parts), state')
        | PError e -> Error e
    | Tokens.Private :: Let :: _ ->
        parseLetOrFunc row state Visibility.Private
    | Let :: _ ->
        parseLetOrFunc row state Visibility.Public
    | Tokens.Private :: Extern :: _ ->
        parseExtern { row with Expressions = row.Expressions.Tail } loc state Visibility.Private
    | Extern :: _ ->
        parseExtern row loc state Visibility.Public
    | Struct :: _ ->
        parseStructChain row state
    | _ ->
        match runOnRow pExprComplete row state with
        | POk (expr, _, state') -> Ok (expr, state')
        | PError e -> Error e

and private parseExtern (row: Row) (loc: SourceLocation) (state: ParseState) (visibility: Visibility) : Result<ExpressionNode * ParseState, CompileError> =
    let parser =
        pExtern visibility >>= fun details ->
            registerSymbol details.Identifier details.Parameters.Length |>> fun () -> details
    match runOnRow parser row state with
    | POk (details, _, state') -> Ok (nodeAt loc (ExternDeclaration details), state')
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
            let typeParams, rest =
                match rest with
                | { Token = TypeParamList names } :: afterParams -> names, afterParams
                | _ -> [], rest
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
            | Some _ when not typeParams.IsEmpty ->
                Error { Message = $"'{funcName}' is not a function; only functions can have type parameters"
                        Line = nameToken.Line; Column = nameToken.Column; Length = nameToken.Length }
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
                        match row.Body, valueTokens with
                        | [], _ -> Ok None
                        | _, t :: _ ->
                            Error { Message = $"'{funcName}' has both an inline value and an indented value"
                                    Line = t.Line; Column = t.Column; Length = t.Length }
                        | rows, [] ->
                            match parseBody rows state with
                            | Error e -> Error e
                            | Ok (_ :: extra :: _, _) ->
                                Error { Message = $"the value of '{funcName}' must be a single expression"
                                        Line = extra.Location.StartLine; Column = extra.Location.StartCol; Length = TokenLength 1 }
                            | Ok (exprs, _) -> Ok (List.tryHead exprs)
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
                        Ok ({ Expr = LetBindingExpression { Name = funcName; Type = annotation; Value = valExpr; Visibility = visibility }
                              Location = loc }, state')
            | None ->
                // function definition — tokens before `=` are parameters
                parseFunctionDef funcName typeParams rest row.Body visibility recursion loc state
    | [] ->
        Error (CompileError.Empty "Expected name after let")

and parseFunctionDef (name: string) (typeParams: string list) (afterName: TokenWithMetadata list) (bodyRows: Row list)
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
                TypeParams = typeParams
            }
            Ok ({ Expr = FunctionDefinitionExpression (FunctionDefinition details); Location = loc }, state''')

and parseMod (row: Row) (state: ParseState) : Result<ExpressionNode * ParseState, CompileError> =
    let loc = rowLocation row
    match runOnRow (expect Mod >>. expectNameOrQualifiedParts) row state with
    | PError e -> Error e
    | POk (parts, _, state') ->
        match row.Body with
        | [] -> Ok (nodeAt loc (ModuleDeclaration (parts, [])), state')
        | body ->
            match parseModBody body state' with
            | Error e -> Error e
            | Ok (bodyExprs, state'') ->
                Ok (nodeAt loc (ModuleDeclaration (parts, bodyExprs)), state'')

and parseModBody (bodyRows: Row list) (state: ParseState) : Result<ExpressionNode list * ParseState, CompileError> =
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
        | None -> Ok (nodes, st)

and parseStructChain (row: Row) (state: ParseState) : Result<ExpressionNode * ParseState, CompileError> =
    let loc = rowLocation row
    match runOnRow (expect Struct >>. expectName) row state with
    | PError e -> Error e
    | POk (name, _, _) when isTypeParamName name ->
        let nameToken = row.Expressions.[1]
        Error { Message = $"`{name}` is a type-parameter name and can't name a struct (ADR-0010.1p)"
                Line = nameToken.Line; Column = nameToken.Column; Length = nameToken.Length }
    | POk (name, afterName, state') ->
        let typeParams, afterName =
            match afterName with
            | { Token = TypeParamList names } :: rest -> names, rest
            | _ -> [], afterName
        // register type before parsing body (allows self-referential structs)
        let state' =
            match registerType name [] state' with
            | POk ((), _, s) -> s
            | _ -> state'
        match pStructBody afterName state' with
        | PError e -> Error e
        | POk (fields, _, state'') ->
            Ok (nodeAt loc (StructExpression { Name = name; Fields = fields; TypeParams = typeParams }), state'')

and parseBody (bodyRows: Row list) (state: ParseState) : Result<ExpressionNode list * ParseState, CompileError> =
    match parseRows bodyRows state with
    | Error e -> Error e
    | Ok (nodes, st) ->
        match nodes |> List.tryFind (fun node -> node.Expr.IsExternDeclaration) with
        | Some node ->
            Error { Message = "`extern` can't be declared inside a `let`; move it to the top of the file or `mod`"
                    Line = node.Location.StartLine; Column = node.Location.StartCol; Length = TokenLength 6 }
        | None -> Ok (nodes, st)

/// Sibling rows: groups `let rec` rows with their `and` rows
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
            | t :: _ when t.Token = AndKeyword ->
                match acc with
                | { Expr = FunctionDefinitionExpression (FunctionDefinition previous) } :: _ when previous.Recursion <> NonRecursive ->
                    parseLetOrFunc r st previous.Visibility |> Result.map (fun (node, st') -> node, rest, st') |> next
                | _ -> Error (rowError t "'and' must follow a 'let rec' function")
            | _ -> parseRow r st |> Result.map (fun (node, st') -> node, rest, st') |> next
    joinContinuations rows |> Result.bind (fun joined -> loop [] joined state)

and private rowError (token: TokenWithMetadata) (message: string) : CompileError =
    { Message = message; Line = token.Line; Column = token.Column; Length = token.Length }

/// A row starting with `|` continues the `then` chain on the row above: its tokens join that row
and private joinContinuations (rows: Row list) : Result<Row list, CompileError> =
    let step (acc: Result<Row list, CompileError>) (row: Row) =
        match acc, row.Expressions with
        | Error e, _ -> Error e
        | Ok joined, t :: _ when t.Token = Pipe ->
            match joined, row.Body with
            | _, _ :: _ -> Error (rowError t "a '|' branch can't be an indented block; keep it on one row")
            | [], [] -> Error (rowError t "a '|' row must continue a 'then' on the row above")
            | above :: _, [] when not above.Body.IsEmpty -> Error (rowError t "a '|' row can't continue a row that has an indented block")
            | above :: earlier, [] -> Ok ({ above with Expressions = above.Expressions @ row.Expressions } :: earlier)
        | Ok joined, _ -> Ok (row :: joined)
    rows |> List.fold step (Ok []) |> Result.map List.rev

// --- Entry point ---

/// Parse a list of top-level rows into expression nodes, threading state
let parseFile (rows: Row list) (state: ParseState) : Result<ExpressionNode list * ParseState, CompileError> =
    parseRows rows state
