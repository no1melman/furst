module Lexer

open System.Text
open FParsec
open Parsers
open Types

module List =
  let fromPair (input: 'a * 'a) =
    [ fst input; snd input ]

  ()

let pWhitespace =
  skipAnyOf (seq { ' '; '\t'; '\f' })
let pManyWhitespace1 =
  skipMany1 pWhitespace
let pManyWhitespace =
  skipMany pWhitespace

let typedParameterParser =
  pipe5
    enclosementOpenOperatorTokenParser
    (pManyWhitespace >>. parameterTokenParser .>> pManyWhitespace)
    (typeIdentifierTokenParser .>> pManyWhitespace1)
    typeChoicesTokenParser
    enclosementClosedOperatorTokenParser
    (fun openP param ti typ closeP -> [openP; param; ti; typ; closeP])
    <?> "Expect typed parameter :: (a: string)"

let singleParameterParser =
  parameterTokenParser |>> List.singleton

/// `()` as a parameter is the unit pattern, lexed as `(_: unit)`
let unitParameterParser =
  attempt (enclosementOpenOperatorTokenParser .>> pManyWhitespace .>>. enclosementClosedOperatorTokenParser)
  |>> fun (openP, closeP) ->
        let at token = { openP with Token = token; Length = TokenLength 1 }
        [ openP; at (Parameter "_"); at TypeIdentifier; at (TypeDefinition Unit); closeP ]

let parameterDefinitionParser =
  sepEndBy1 (attempt singleParameterParser <|> unitParameterParser <|> typedParameterParser) pWhitespace
  |>> List.collect id

let letNameParser =
  (attempt operatorNameParser |>> List.singleton)
  <|> (wordTokenParser <?> "Expecting variable identifier" .>>. opt typeParamListTokenParser
       |>> fun (name, typeParams) -> name :: Option.toList typeParams)

let private bindingHeadParser (introducer: Parser<TokenWithMetadata list>) =
  pipe5
    (introducer .>> pManyWhitespace)
    (letNameParser .>> pManyWhitespace)
    (opt (parameterDefinitionParser .>> pManyWhitespace))
    (opt (typeIdentifierTokenParser .>> pManyWhitespace1 .>>. typeChoicesTokenParser .>> pManyWhitespace1 |>> List.fromPair ) .>> pManyWhitespace)
    assignmentSymbolTokenParser
    (fun introducerTokens variableName maybeParameters maybeVariableType assignment ->
        let variableType = maybeVariableType |> Option.defaultValue []
        let parameters = maybeParameters |> Option.defaultValue []
        [ yield! introducerTokens; yield! variableName; yield! parameters; yield! variableType; assignment ])

let letBlockParser =
  let letIntroducer =
    (letWordTokenParser <?> "Expecting let keyword" .>> pManyWhitespace)
    .>>. opt (recWordTokenParser .>> pManyWhitespace1)
    |>> fun (letToken, recToken) -> letToken :: Option.toList recToken
  pipe2
    (opt (privateWordTokenParser .>> pManyWhitespace))
    (bindingHeadParser letIntroducer)
    (fun maybePrivate tokens ->
        match maybePrivate with
        | Some privateToken -> [ privateToken; yield! tokens ]
        | None -> tokens)

let andBlockParser =
  bindingHeadParser (andWordTokenParser .>> pManyWhitespace1 |>> List.singleton)

let externBlockParser =
  let introducer =
    attempt (opt (privateWordTokenParser .>> pManyWhitespace) .>>. externWordTokenParser) .>> pManyWhitespace
    |>> fun (maybePrivate, externToken) -> Option.toList maybePrivate @ [ externToken ]
  pipe5
    introducer
    (opt (cSymbolTokenParser .>> pManyWhitespace))
    (wordTokenParser <?> "Expecting a name for the C function" .>>. opt typeParamListTokenParser .>> pManyWhitespace)
    (opt (parameterDefinitionParser .>> pManyWhitespace))
    (opt (typeIdentifierTokenParser .>> pManyWhitespace1 .>>. typeChoicesTokenParser |>> List.fromPair))
    (fun introducerTokens symbol (name, typeParams) parameters returnType ->
        [ yield! introducerTokens; yield! Option.toList symbol; name; yield! Option.toList typeParams
          yield! Option.defaultValue [] parameters; yield! Option.defaultValue [] returnType ])

let fieldParser =
  pipe3
    (spaces >>. wordTokenParser .>> spaces <?> "Expecting a field name")
    (typeIdentifierTokenParser .>> spaces1 <?> "Expecting field separator (:)")
    (typeChoicesTokenParser <?> "Expecting field type")
    (fun a b c -> [a; b; c])

let structContent =
  pipe3
    openBracesTokenParser
    (sepEndBy fieldParser spaces1)
    closedBracesTokenParser
    (fun openB fields closeB ->
        let flatten = fields |> List.collect id
        [ openB; yield! flatten; closeB ])

let emptyBraces =
  openBracesTokenParser .>> spaces .>>. closedBracesTokenParser
  |>> List.fromPair

let structParser =
  let structName = wordTokenParser <?> "Expecting a struct name"
  pipe3
    structWordTokenParser
    (spaces1 >>. structName .>>. opt typeParamListTokenParser .>> spaces1 |>> fun (name, typeParams) -> name :: Option.toList typeParams)
    (attempt emptyBraces <|> structContent)
    (fun a b c -> [ a; yield! b; yield! c ])

let indentTokenParser =
  manySatisfy (fun c -> c = ' ' || c = '\t') |>> fun spaces -> spaces.Length

/// Dynamic parser: tries to match registered user-defined operators (longest first)
let userOperatorTokenParser : Parser<TokenWithMetadata, BlockScopeParserState> =
    fun stream ->
        let state = stream.UserState
        if state.Operators.IsEmpty then
            Reply(Error, expected "no operators registered")
        else
            // sort by length descending so longest match wins
            let sorted = state.Operators |> Map.toList |> List.sortByDescending (fun (sym, _) -> sym.Length)
            let mutable found = false
            let mutable result = Reply(Error, expected "no operator match")
            for (sym, opName) in sorted do
                if not found then
                    let startPos = stream.Position
                    let startIndex = stream.Index
                    let mutable matched = true
                    for c in sym do
                        if matched && not (stream.IsEndOfStream) && stream.Peek() = c then
                            stream.Skip()
                        else
                            matched <- false
                    if matched then
                        found <- true
                        let endPos = stream.Position
                        let length = int (endPos.Column - startPos.Column)
                        result <- Reply({ Line = Line startPos.Line
                                          Column = Column startPos.Column
                                          Length = TokenLength length
                                          Token = OperatorUse opName })
                    else
                        stream.Seek(startIndex)
            result

let private unexpectedCharacter = "unexpected character"
let private neverClosed = "is never closed"

let private undefinedSlashSlashMessage = "`//` isn't defined as an operator; comments go on their own line"

let private undefinedSlashSlashParser : Parser<TokenWithMetadata> =
  lookAhead (pstring "//") >>. failFatally undefinedSlashSlashMessage

let tokenParser =
  choice [
    modWordTokenParser
    openWordTokenParser
    libWordTokenParser
    privateWordTokenParser
    letWordTokenParser
    structWordTokenParser
    openBracesTokenParser
    closedBracesTokenParser
    gotoSymbolTokenParser
    assignmentSymbolTokenParser
    enclosementOpenOperatorTokenParser
    enclosementClosedOperatorTokenParser
    attempt userOperatorTokenParser
    undefinedSlashSlashParser
    barBarBarSymbolTokenParser
    barBarSymbolTokenParser
    pipeSymbolTokenParser
    ampAmpAmpSymbolTokenParser
    ampAmpSymbolTokenParser
    hatHatHatSymbolTokenParser
    tildeTildeTildeSymbolTokenParser
    lessLessLessSymbolTokenParser
    greaterGreaterGreaterSymbolTokenParser
    lessGreaterSymbolTokenParser
    lessEqualSymbolTokenParser
    greaterEqualSymbolTokenParser
    additionSymbolTokenParser
    subtractionSymbolTokenParser
    multiplySymbolTokenParser
    slashSymbolTokenParser
    percentSymbolTokenParser
    semiColonSymbolTokenParser
    greaterThanSymbolTokenParser
    lessThanSymbolTokenParser
    matchWordTokenParser
    typeWordTokenParser
    numberLiteralTokenParser
    charLiteralTokenParser
    byteStringTokenParser
    fieldSuffixTokenParser
    qualifiedNameParser
  ]

let (<!>) (p: Parser<_,_>) _label : Parser<_,_> = p

/// Newlines inside `{ }` and `[ ]` separate items, so they lex as `;`.
let private groupLineBreakParser : Parser<TokenWithMetadata> =
  withPosition (many1 (attempt (pManyWhitespace >>. newline)) >>. pManyWhitespace >>% SemiColonTerminator)

let private commaMessage = "separate items with `;` or a newline, not `,`"

let private groupError (opening: TokenWithMetadata) : Parser<TokenWithMetadata> =
  let (Line line), (Column col) = opening.Line, opening.Column
  let symbol = match opening.Token with OpenBracket -> "[" | _ -> "{"
  (eof >>. fail $"`{symbol}` at line {line}, column {col} {neverClosed}")
  <|> (lookAhead anyChar >>= function
        | ',' -> fail commaMessage
        | c -> fail $"{unexpectedCharacter} '{c}'")

let groupParser, private groupParserRef = createParserForwardedToRef<TokenWithMetadata list, BlockScopeParserState> ()

groupParserRef.Value <-
  let item =
    choice [
      groupLineBreakParser |>> List.singleton
      groupParser .>> pManyWhitespace
      notFollowedBy (pchar '}') >>. tokenParser .>> pManyWhitespace |>> List.singleton
    ]
  let group (opening: Parser<TokenWithMetadata>) (closing: Parser<TokenWithMetadata>) =
    opening .>> pManyWhitespace >>= fun openToken ->
      many item .>>. (closing <|> groupError openToken)
      |>> fun (inner, closeToken) -> [ openToken; yield! List.collect id inner; closeToken ]
  group openBracesTokenParser closedBracesTokenParser
  <|> group openBracketTokenParser closedBracketTokenParser

let pPotentialExpr =
  (attempt letBlockParser <!> "let block")
  <|> attempt andBlockParser
  <|> externBlockParser
  <|> groupParser
  <|> (tokenParser |>> List.singleton <!> "Token parser")

let alwaysSome _ : TokenWithMetadata list option =
  Some []

let pOptionExpr : Parser<TokenWithMetadata list option> =
  pMatch [
    (structWordTokenParser |>> alwaysSome, (attempt structParser |>> Some))
    (noneOf (seq { '\n' }) |>> alwaysSome, (many1 (pPotentialExpr .>> pManyWhitespace) |>> List.collect id) |>> Some)
    (anyOf (seq { '\n' }) |>> alwaysSome, preturn None)
    (eof |>> alwaysSome, preturn None)
  ] <!> "Match Block"

let pLineExpr =
  sepEndBy1 (indentTokenParser
             .>>. pOptionExpr
             |>> fun (indent, expr) ->
                    expr
                    |> Option.map (fun e -> { Indent = indent; Expressions = e; Body = [] })
  ) newline

/// Every character must lex; otherwise the rest of the file would be silently dropped
let private pEndOfInput : Parser<unit> =
  eof <|> (lookAhead anyChar >>= fun c -> fail $"{unexpectedCharacter} '{c}'")

let nestRows (items: Row list) =
    let rec nest (rows: Row list) =
        match rows with
        | [] -> []
        | head :: rest ->
            let body = rest |> List.takeWhile (fun row -> row.Indent > head.Indent)
            { head with Body = nest body } :: nest (List.skip body.Length rest)
    nest items

let private camelCase (name: string) =
  match name.Split('_', System.StringSplitOptions.RemoveEmptyEntries) |> Array.toList with
  | [] -> name
  | first :: rest -> first + (rest |> List.map (fun part -> string (System.Char.ToUpper part.[0]) + part.[1..]) |> String.concat "")

let rec private typeWords (typeDef: TypeDefinitions) : string list =
  match typeDef with
  | UserDefined name -> name.Split('.') |> Array.toList
  | Applied (head, args) -> typeWords head @ List.collect typeWords args
  | FixedArray (element, _) -> typeWords element
  | _ -> []

let private wordsOf (token: Tokens) : string list =
  match token with
  | Name (Word w) -> [ w ]
  | Parameter p -> [ p ]
  | QualifiedName parts -> parts
  | FieldSuffix fields -> fields
  | TypeDefinition typeDef -> typeWords typeDef
  | _ -> []

/// `_` is only the wildcard on its own (ADR-0014.1p)
let private underscoreError (docName: string) (rows: Row list) : string option =
  let rec tokens (row: Row) = row.Expressions @ List.collect tokens row.Body
  rows
  |> List.collect tokens
  |> List.tryPick (fun token ->
       wordsOf token.Token
       |> List.tryFind (fun word -> word <> "_" && word.Contains '_')
       |> Option.map (fun word ->
            let (Line line), (Column col) = token.Line, token.Column
            $"{docName}:{line}:{col}: identifiers can't contain '_'; write `{camelCase word}`"))

let private malformedTypeError (docName: string) (rows: Row list) : string option =
  let rec tokens (row: Row) = row.Expressions @ List.collect tokens row.Body
  rows
  |> List.collect tokens
  |> List.tryPick (fun token ->
       match token.Token with
       | MalformedType message ->
           let (Line line), (Column col) = token.Line, token.Column
           Some $"{docName}:{line}:{col}: {message}"
       | _ -> None)

type private SourceLine =
  | Blank
  | Comment of column: int
  | Code

let private classify (line: string) =
  let trimmed = line.TrimStart(' ', '\t', '\f')
  if trimmed.TrimEnd('\r').Length = 0 then Blank
  elif trimmed.StartsWith "//" then Comment (line.Length - trimmed.Length + 1)
  else Code

/// ADR-0015: comment lines are checked, then blanked so line numbers stay put.
/// Extra pass over the source, and each comment rescans for its neighbours; tracking the previous row while lexing would do it in one pass.
let private stripComments (docName: string) (code: string) : Result<string, string> =
  let lines = code.Split '\n'
  let kinds = lines |> Array.map classify
  let neighbour step i =
    Seq.initInfinite (fun n -> i + step * (n + 1))
    |> Seq.takeWhile (fun j -> j >= 0 && j < kinds.Length)
    |> Seq.map (fun j -> kinds.[j])
    |> Seq.tryFind ((<>) Blank)
  let check i kind =
    match kind with
    | Comment col ->
        let at message = Some $"{docName}:{i + 1}:{col}: {message}"
        if lines.[i].Substring(col - 1).StartsWith "///" then at "`///` is reserved for documentation"
        else
          match neighbour -1 i, neighbour 1 i with
          | Some (Comment _), _ | _, Some (Comment _) -> at "comments can't be next to each other; write one line"
          | Some Code, Some Code -> None
          | _ -> at "a comment needs code above and below it"
    | _ -> None
  match kinds |> Array.indexed |> Array.tryPick (fun (i, kind) -> check i kind) with
  | Some error -> Result.Error error
  | None ->
      lines
      |> Array.mapi (fun i line -> match kinds.[i] with Comment _ -> "" | _ -> line)
      |> String.concat "\n"
      |> Result.Ok

/// Messages that say enough without FParsec's list of expected tokens
let private standsAlone (message: string) =
  message.StartsWith unexpectedCharacter
  || message.EndsWith neverClosed
  || message = commaMessage
  || message = undefinedSlashSlashMessage

let private lex docName code =
  runParserOnString (pLineExpr .>> pEndOfInput) BlockScopeParserState.Default docName code
  |> function
     | Success (lines, _, _) ->
         let parsedLines =
           lines
           |> List.choose id
         let rows = parsedLines |> nestRows
         match malformedTypeError docName rows |> Option.orElseWith (fun () -> underscoreError docName rows) with
         | Some error -> Result.Error error
         | None -> Result.Ok rows
     | Failure (e, error, _) ->
         let unexpected =
           ErrorMessageList.ToSortedArray error.Messages
           |> Array.tryPick (function
                | :? ErrorMessage.Message as m when standsAlone m.String -> Some m.String
                | _ -> None)
         match unexpected with
         | Some message -> Result.Error $"{docName}:{error.Position.Line}:{error.Position.Column}: {message}"
         | None -> Result.Error e

let tokenise docName code =
  stripComments docName code |> Result.bind (lex docName)


let private escapeByte (value: byte) : string =
  match char value with
  | '"' -> "\\\""
  | '\\' -> "\\\\"
  | c when c >= ' ' && c <= '~' -> string c
  | _ -> $"\\x%02X{value}"

/// `b"..."` source text for the bytes, for printing tokens and the AST
let byteStringText (bytes: byte[]) =
  let text = bytes |> Array.map escapeByte |> String.concat ""
  $"b\"{text}\""

let rec printRow (row: Row) : unit =
  let sb = StringBuilder()
  let append (s: string) = sb.Append(s) |> ignore

  row.Expressions
  |> List.iter (fun tokenWithMeta ->
       match tokenWithMeta.Token with
       | Mod
       | Open
       | Lib
       | Private
       | Let
       | Extern
       | Struct
       | Goto
       | Assignment
       | Pipe
       | Addition
       | Subtraction
       | Multiply
       | SemiColonTerminator
       | GreaterThan
       | LessThan
       | Match
       | TypeIdentifier
       | Type as t -> sprintf "%s " (t.ToString().ToLowerInvariant()) |> append
       | Slash -> "/ " |> append
       | Percent -> "% " |> append
       | LessGreater -> "<> " |> append
       | LessEqual -> "<= " |> append
       | GreaterEqual -> ">= " |> append
       | AmpAmp -> "&& " |> append
       | BarBar -> "|| " |> append
       | AmpAmpAmp -> "&&& " |> append
       | BarBarBar -> "||| " |> append
       | HatHatHat -> "^^^ " |> append
       | TildeTildeTilde -> "~~~ " |> append
       | LessLessLess -> "<<< " |> append
       | GreaterGreaterGreater -> ">>> " |> append
       | NotKeyword -> "not " |> append
       | IfKeyword -> "if " |> append
       | ThenKeyword -> "then " |> append
       | ElseKeyword -> "else " |> append
       | ElifKeyword -> "elif " |> append
       | RecKeyword -> "rec " |> append
       | AndKeyword -> "and " |> append
       | TypeDefinition t -> sprintf "%s " (typeName t) |> append
       | MalformedType message -> sprintf "(MalformedType %s) " message |> append
       | TypeParamList names -> sprintf "<%s> " (String.concat ", " names) |> append
       | Parameter p -> sprintf "(Parameter %s) " p |> append
       | Name (Word w) -> sprintf "%s " w |> append
       | QualifiedName parts -> sprintf "%s " (System.String.Join(".", parts)) |> append
       | FieldSuffix fields -> sprintf ".%s " (System.String.Join(".", fields)) |> append
       | NumberLiteral (IntValue (i, kind)) -> sprintf "%O%s " i (typeName kind) |> append
       | NumberLiteral (FloatValue (f, kind)) -> sprintf "%g%s " f (typeName kind) |> append
       | BooleanLiteral b -> sprintf "%b " b |> append
       | CharacterLiteral c -> sprintf "'%s' " (System.Char.ConvertFromUtf32 c) |> append
       | ByteStringLiteral bytes -> $"{byteStringText bytes} " |> append
       | CSymbol symbol -> sprintf "\"%s\" " symbol |> append
       | OperatorName n -> sprintf "%s " n |> append
       | OperatorUse n -> sprintf "%s " n |> append
       | NoToken -> ()
       | OpenBrace -> "{ " |> append
       | ClosedBrace -> "} " |> append
       | OpenParen -> "( " |> append
       | ClosedParen -> ") " |> append
       | OpenBracket -> "[ " |> append
       | ClosedBracket -> "] " |> append
       )

  printfn "%s%s" (System.String(' ', row.Indent)) (sb.ToString())

  row.Body |> List.iter printRow
