module StatementParser

open Types
open Ast
open TokenCombinators
open ExpressionParser

/// Typed parameter: (name: type)
let pTypedParam : TParser<ParameterExpression> =
    expect OpenParen >>. (
        fun tokens state ->
            // accept either Name or Parameter token for the param name
            match tokens with
            | t :: rest ->
                let nameStr =
                    match t.Token with
                    | Name (Word n) -> Some n
                    | Parameter p -> Some p
                    | _ -> None
                match nameStr with
                | Some n ->
                    (expect TypeIdentifier >>. expectType .>> expect ClosedParen
                     |>> fun td -> { Name = Word n; Type = td }) rest state
                | None ->
                    PError { Message = $"Expected parameter name, got {t.Token}"; Line = t.Line; Column = t.Column; Length = t.Length }
            | [] -> PError (CompileError.Empty "Expected parameter name")
    )

/// Untyped parameter: bare name
let pUntypedParam : TParser<ParameterExpression> =
    fun tokens state ->
        match tokens with
        | t :: rest ->
            match t.Token with
            | Name (Word n) -> POk ({ Name = Word n; Type = Inferred }, rest, state)
            | Parameter p -> POk ({ Name = Word p; Type = Inferred }, rest, state)
            | _ -> PError { Message = $"Expected parameter, got {t.Token}"; Line = t.Line; Column = t.Column; Length = t.Length }
        | [] -> PError (CompileError.Empty "Expected parameter")

/// Parse parameters before `=`: mixed typed/untyped
let pParams : TParser<ParameterExpression list> =
    let pParam = pTypedParam <|> pUntypedParam
    many pParam

let private isCIdentifier (symbol: string) =
    symbol <> ""
    && not (System.Char.IsAsciiDigit symbol.[0])
    && symbol |> Seq.forall (fun c -> System.Char.IsAsciiLetterOrDigit c || c = '_')

let private pCSymbol : TParser<string option> =
    fun tokens state ->
        match tokens with
        | ({ Token = CSymbol symbol } as t) :: rest ->
            if isCIdentifier symbol then POk (Some symbol, rest, state)
            else pfailAt $"\"{symbol}\" isn't a C function name" t tokens state
        | _ -> POk (None, tokens, state)

let private pExternReturn (name: TokenWithMetadata) (parameters: ParameterExpression list) : TParser<TypeDefinitions> =
    fun tokens state ->
        match tokens with
        | ({ Token = TypeParamList _ } as t) :: _ ->
            pfailAt "an `extern` can't be generic; a C function has fixed types" t tokens state
        | ({ Token = OpenParen | Parameter _ } as t) :: _ ->
            pfailAt "every `extern` parameter needs a type, e.g. `(count: i32)`" t tokens state
        | _ when parameters.IsEmpty ->
            pfailAt "an `extern` needs parameters; write `()` if the C function takes none" name tokens state
        | { Token = TypeIdentifier } :: { Token = TypeDefinition returnType } :: rest when returnType <> Inferred ->
            match rest with
            | [] -> POk (returnType, [], state)
            | t :: _ -> pfailAt "an `extern` ends after its return type; it has no body" t tokens state
        | _ -> pfailAt "an `extern` needs a return type; write `: unit` if the C function returns nothing" name tokens state

/// extern "symbol" name (param: type) : type
let pExtern (visibility: Visibility) : TParser<ExternFunction> =
    let pWrittenType =
        pTypedParam >>= fun parameter ->
            if parameter.Type = Inferred then pfail "Expected a written type" else preturn parameter
    expect Extern >>. pCSymbol .>>. (fun tokens state -> (expectName |>> fun name -> name, tokens.Head) tokens state)
    >>= fun (symbol, (name, nameToken)) ->
        many pWrittenType >>= fun parameters ->
            pExternReturn nameToken parameters |>> fun returnType ->
                { Identifier = name
                  Symbol = defaultArg symbol name
                  Parameters = parameters
                  ReturnType = returnType
                  Visibility = visibility }

/// Parse a let binding value (tokens after `=`)
let pLetBinding (name: string) : TParser<ExpressionNode> =
    expect Assignment >>. pExprComplete

/// lib declaration: lib Name or lib Qualified.Name
let pLibDecl : TParser<string list> =
    expect Lib >>. expectNameOrQualifiedParts

/// open declaration: open Name or open Qualified.Name
let pOpenDecl : TParser<string list> =
    expect Open >>. expectNameOrQualifiedParts

/// Struct field: name: type
let pStructField : TParser<string * TypeDefinitions> =
    fun tokens state ->
        match tokens with
        | t :: rest ->
            match t.Token with
            | Name (Word n) ->
                (expect TypeIdentifier >>. expectType |>> fun td -> (n, td)) rest state
            | _ -> PError { Message = $"Expected field name, got {t.Token}"; Line = t.Line; Column = t.Column; Length = t.Length }
        | [] -> PError (CompileError.Empty "Expected field name")

/// Struct body: { field1: type1  field2: type2 ... }
let pStructBody : TParser<(string * TypeDefinitions) list> =
    expect OpenBrace >>. many pStructField .>> expect ClosedBrace
