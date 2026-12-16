module Parsers

open FParsec
open Types

type IndentationCapture =
    | NoStatus
    | WeveLeftTheMethod
    | JustJumpedIn

type BlockScopeParserState =
  {
    Depth: int
    Capture: IndentationCapture
    Operators: Map<string, string>  // symbol string (e.g. "|>") -> operator name (e.g. "(|>)")
  }
  static member Default = { Depth = 0; Capture = NoStatus; Operators = Map.empty }
type Parser<'t> = Parser<'t, BlockScopeParserState>

let isIdentifierChar c = c <> ' ' && (isLetter c || isDigit c)
/// Words lex with `_` so a misplaced one is reported with the whole word; only a lone `_` is valid (Lexer.underscoreError)
let wordParser = many1Satisfy (fun c -> isIdentifierChar c || c = '_')

// Helper to capture position metadata for tokens
let withPosition (p: Parser<Tokens, _>) : Parser<TokenWithMetadata, _> =
  pipe3 getPosition p getPosition (fun startPos token endPos ->
    let length = int (endPos.Column - startPos.Column)
    { Line = Line startPos.Line
      Column = Column startPos.Column
      Length = TokenLength length
      Token = token })

let private keyword (word: string) : Parser<string> =
  attempt (pstring word .>> notFollowedBy (satisfy (fun c -> isIdentifierChar c || c = '_')))

let modWordTokenParser : Parser<_> = withPosition (keyword "mod" >>% Mod)
let openWordTokenParser : Parser<_> = withPosition (keyword "open" >>% Open)
let libWordTokenParser : Parser<_> = withPosition (keyword "lib" >>% Lib)
let privateWordTokenParser : Parser<_> = withPosition (keyword "private" >>% Private)
let letWordTokenParser : Parser<_> = withPosition (keyword "let" >>% Let)
let externWordTokenParser : Parser<_> = withPosition (keyword "extern" >>% Extern)
let recWordTokenParser : Parser<_> = withPosition (keyword "rec" >>% RecKeyword)
let andWordTokenParser : Parser<_> = withPosition (keyword "and" >>% AndKeyword)
let structWordTokenParser : Parser<_> = withPosition (keyword "struct" <?> "Expecting struct" >>% Struct)
let openBracesTokenParser : Parser<_> = withPosition (pstring "{" >>% OpenBrace)
let closedBracesTokenParser : Parser<_> = withPosition (pstring "}" >>% ClosedBrace)
let openBracketTokenParser : Parser<_> = withPosition (pstring "[" >>% OpenBracket)
let closedBracketTokenParser : Parser<_> = withPosition (pstring "]" >>% ClosedBracket)
let gotoSymbolTokenParser : Parser<_>  = withPosition (pstring "->" >>% Goto)
let assignmentSymbolTokenParser : Parser<_>  = withPosition (pchar '=' >>% Assignment)
let enclosementOpenOperatorTokenParser : Parser<_>  = withPosition (pstring "(" >>% OpenParen)
let enclosementClosedOperatorTokenParser : Parser<_> = withPosition (pstring ")" >>% ClosedParen)
let pipeSymbolTokenParser : Parser<_>  = withPosition (pstring "|" >>% Pipe)
let additionSymbolTokenParser : Parser<_>  = withPosition (pchar '+' >>% Addition)
let subtractionSymbolTokenParser : Parser<_>  = withPosition (pchar '-' >>% Subtraction)
let multiplySymbolTokenParser : Parser<_>  = withPosition (pchar '*' >>% Multiply)
let semiColonSymbolTokenParser : Parser<_> = withPosition (pstring ";" >>% SemiColonTerminator)
let greaterThanSymbolTokenParser : Parser<_>  = withPosition (pstring ">" >>% GreaterThan)
let lessThanSymbolTokenParser : Parser<_> = withPosition (pstring "<" >>% LessThan)
let matchWordTokenParser : Parser<_> = withPosition (keyword "match" >>% Match)
let typeWordTokenParser : Parser<_> = withPosition (keyword "type" >>% Type)
let slashSymbolTokenParser : Parser<_> = withPosition (pchar '/' >>% Slash)
let percentSymbolTokenParser : Parser<_> = withPosition (pchar '%' >>% Percent)
let barBarBarSymbolTokenParser : Parser<_> = withPosition (pstring "|||" >>% BarBarBar)
let barBarSymbolTokenParser : Parser<_> = withPosition (pstring "||" >>% BarBar)
let ampAmpAmpSymbolTokenParser : Parser<_> = withPosition (pstring "&&&" >>% AmpAmpAmp)
let ampAmpSymbolTokenParser : Parser<_> = withPosition (pstring "&&" >>% AmpAmp)
let hatHatHatSymbolTokenParser : Parser<_> = withPosition (pstring "^^^" >>% HatHatHat)
let tildeTildeTildeSymbolTokenParser : Parser<_> = withPosition (pstring "~~~" >>% TildeTildeTilde)
let lessLessLessSymbolTokenParser : Parser<_> = withPosition (pstring "<<<" >>% LessLessLess)
let greaterGreaterGreaterSymbolTokenParser : Parser<_> = withPosition (pstring ">>>" >>% GreaterGreaterGreater)
let lessGreaterSymbolTokenParser : Parser<_> = withPosition (pstring "<>" >>% LessGreater)
let lessEqualSymbolTokenParser : Parser<_> = withPosition (pstring "<=" >>% LessEqual)
let greaterEqualSymbolTokenParser : Parser<_> = withPosition (pstring ">=" >>% GreaterEqual)
let private namedType (parts: string list) : TypeDefinitions =
    match parts with
    | [ "_" ] -> Inferred
    | [ word ] ->
        match tryPrimitiveType word with
        | Some primitive -> primitive
        | None when isTypeParamName word -> TypeParam word
        | None -> UserDefined word
    | _ -> UserDefined (String.concat "." parts)

/// Never fails once `<` is read: a malformed type becomes an error value, reported after lexing
/// (a parse failure here would be swallowed by the `attempt` around the whole `let` header)
let private typeExpression, private typeExpressionRef = createParserForwardedToRef<Result<TypeDefinitions, string>, BlockScopeParserState> ()

let private typeArguments : Parser<Result<TypeDefinitions list, string>> =
    let inlineSpaces = skipManySatisfy (fun c -> c = ' ')
    let argument = inlineSpaces >>. (typeExpression <|> preturn (Result.Error "expected a type")) .>> inlineSpaces
    let empty = pchar '>' >>% Result.Error "a type argument can't be empty; use `_` to infer it, e.g. `List<_>`"
    let closed (args: Result<TypeDefinitions, string> list) =
        let collected = args |> List.fold (fun acc arg -> Result.bind (fun xs -> Result.map (fun x -> xs @ [ x ]) arg) acc) (Result.Ok [])
        (pchar '>' >>% collected) <|> preturn (Result.bind (fun _ -> Result.Error "expected `,` or `>` in the type argument list") collected)
    pchar '<' >>. inlineSpaces >>. (empty <|> (sepBy1 argument (pchar ',') >>= closed))

let private arraySize : Parser<Result<int64, string>> =
    let size (text: string) =
        match Seq.forall System.Char.IsAsciiDigit text, System.Int64.TryParse text with
        | true, (true, size) when size > 0L -> Result.Ok size
        | _ -> Result.Error $"`[{text}]` isn't an array size; write a whole number above zero, e.g. `i32[4]`"
    let closed = attempt (pchar '[' >>. manySatisfy (fun c -> c <> ']' && c <> '\n') .>> pchar ']') |>> size
    let unclosed = pchar '[' >>. skipManySatisfy isDigit >>% Result.Error "expected `]` after the array size"
    closed <|> unclosed

typeExpressionRef.Value <-
    let arrayOf (element: Result<TypeDefinitions, string>) (size: Result<int64, string>) =
        element |> Result.bind (fun element -> size |> Result.map (fun size -> FixedArray (element, size)))
    sepBy1 wordParser (pchar '.') .>>. opt typeArguments .>>. many arraySize |>> fun ((parts, args), sizes) ->
        let named =
            match args with
            | None -> Result.Ok (namedType parts)
            | Some args -> args |> Result.map (fun args -> Applied (namedType parts, args))
        List.fold arrayOf named sizes

let typeChoicesTokenParser : Parser<_> =
    withPosition (typeExpression |>> function Result.Ok t -> TypeDefinition t | Result.Error message -> MalformedType message)
let typeIdentifierTokenParser : Parser<_> = withPosition (pchar ':' >>% TypeIdentifier)

/// `<T, TKey>` after a function or struct name; like types, a bad list becomes a MalformedType token
let typeParamListTokenParser : Parser<_> =
    let inlineSpaces = skipManySatisfy (fun c -> c = ' ')
    let name = inlineSpaces >>. (wordParser <|> preturn "") .>> inlineSpaces
    let check (names: string list) =
        let duplicate = names |> List.countBy id |> List.tryFind (fun (_, count) -> count > 1)
        match names |> List.tryFind (isTypeParamName >> not), duplicate with
        | Some "", _ -> MalformedType "expected a type parameter name"
        | Some bad, _ -> MalformedType $"`{bad}` isn't a type-parameter name; use a single capital (`T`) or `T` followed by a capital (`TKey`)"
        | None, Some (name, _) -> MalformedType $"type parameter `{name}` is declared twice"
        | None, None -> TypeParamList names
    let empty = pchar '>' >>% MalformedType "a type parameter list can't be empty"
    let closed names = (pchar '>' >>% check names) <|> preturn (MalformedType "expected `,` or `>` in the type parameter list")
    withPosition (pchar '<' >>. inlineSpaces >>. (empty <|> (sepBy1 name (pchar ',') >>= closed)))

let isOperatorSymbolChar c = c = '|' || c = '>' || c = '<' || c = '+' || c = '-' || c = '*' || c = '/'

let private symbolCharToWord (c: char) : string =
    match c with
    | '|' -> "pipe"
    | '>' -> "gt"
    | '<' -> "lt"
    | '+' -> "add"
    | '-' -> "sub"
    | '*' -> "mul"
    | '/' -> "div"
    | _ -> "unknown"

let mangleOperatorName (symbols: string) : string =
    symbols |> Seq.map symbolCharToWord |> String.concat "_" |> sprintf "op_%s"

/// Parse ( symbols ) as an operator name token, e.g. (|>) -> OperatorName "op_pipe_gt"
/// Max 5 symbol chars
let operatorNameParser : Parser<_> =
    withPosition (
        between (pchar '(') (pchar ')')
            (many1Satisfy2 isOperatorSymbolChar isOperatorSymbolChar)
        >>= fun symbols ->
            if symbols.Length > 5 then
                fail "Operator name must be at most 5 symbol characters"
            else
                let mangledName = mangleOperatorName symbols
                updateUserState (fun st -> { st with Operators = Map.add symbols mangledName st.Operators })
                >>% OperatorName mangledName)

let qualifiedNameParser : Parser<_> =
    withPosition (
        sepBy1 wordParser (pchar '.')
        |>> fun parts ->
            match parts with
            | [ "true" ] -> BooleanLiteral true
            | [ "false" ] -> BooleanLiteral false
            | [ "not" ] -> NotKeyword
            | [ "if" ] -> IfKeyword
            | [ "then" ] -> ThenKeyword
            | [ "else" ] -> ElseKeyword
            | [ "elif" ] -> ElifKeyword
            | [ "rec" ] -> RecKeyword
            | [ "and" ] -> AndKeyword
            | [single] -> single |> Word |> Name
            | parts -> QualifiedName parts)
/// `.a.b` straight after `)`: field access on a parenthesised expression, `(f x).a`
let fieldSuffixTokenParser : Parser<_> =
    withPosition (pchar '.' >>. sepBy1 wordParser (pchar '.') |>> FieldSuffix)
let wordTokenParser : Parser<_> = withPosition (wordParser |>> (Word >> Name))
let cSymbolTokenParser : Parser<_> =
    withPosition (between (pchar '"') (pchar '"') (manySatisfy (fun c -> c <> '"' && c <> '\n')) |>> CSymbol)
let parameterTokenParser : Parser<_> = withPosition (wordParser |>> Parameter)

let private integerSuffixes =
    [ "y", I8; "s", I16; "uy", U8; "us", U16; "u", U32; "L", I64; "UL", U64; "uL", U64 ]

let private digitsWithSeparators (isValidDigit: char -> bool) (label: string) : Parser<string> =
    many1Satisfy2L isValidDigit (fun c -> isValidDigit c || c = '_') label
    >>= fun digits ->
        if digits.EndsWith "_" then fail "numeric separator '_' must be followed by a digit"
        else preturn (digits.Replace("_", ""))

let private radixValue (radix: int) (digits: string) : bigint =
    digits |> Seq.fold (fun acc c -> acc * bigint radix + bigint (System.Convert.ToInt32(string c, 16))) 0I

// hex/binary literals denote bit patterns, so 0xFFy is -1y (as in F#)
let private reinterpretBits (kind: TypeDefinitions) (value: bigint) : bigint =
    match integerBits kind with
    | Some bits when isSignedInteger kind && value >= (1I <<< (bits - 1)) && value < (1I <<< bits) ->
        value - (1I <<< bits)
    | _ -> value

let private integerSuffix (suffix: string) : Parser<TypeDefinitions> =
    match suffix with
    | "" -> preturn I32
    | _ ->
        match integerSuffixes |> List.tryFind (fun (s, _) -> s = suffix) with
        | Some (_, kind) -> preturn kind
        | None when suffix = "f" || suffix = "F" -> fail "float suffix 'f' needs a decimal point, e.g. 1.0f"
        | None -> fail $"invalid numeric literal suffix '{suffix}'"

let numberLiteralTokenParser : Parser<_> =
    let suffix = manySatisfy isIdentifierChar
    let radixLiteral (prefix: string) (radix: int) (isValidDigit: char -> bool) (label: string) =
        attempt (pstringCI prefix) >>. digitsWithSeparators isValidDigit label .>>. suffix
        >>= fun (digits, suffixText) ->
            integerSuffix suffixText
            |>> fun kind -> IntValue (reinterpretBits kind (radixValue radix digits), kind)
    let fraction = attempt (pchar '.' >>. digitsWithSeparators isDigit "fraction digits")
    let exponent =
        attempt (anyOf "eE" >>. opt (anyOf "+-") .>>. many1Satisfy isDigit)
        |>> fun (sign, digits) -> "e" + (sign |> Option.map string |> Option.defaultValue "") + digits
    let decimalLiteral =
        pipe4 (digitsWithSeparators isDigit "digits") (opt fraction) (opt exponent) suffix
            (fun whole frac exp suffixText -> (whole, frac, exp, suffixText))
        >>= fun (whole, frac, exp, suffixText) ->
            match frac, exp with
            | None, None ->
                integerSuffix suffixText |>> fun kind -> IntValue (bigint.Parse whole, kind)
            | _ ->
                let text = whole + (frac |> Option.map ((+) ".") |> Option.defaultValue "") + (exp |> Option.defaultValue "")
                let value = System.Double.Parse(text, System.Globalization.CultureInfo.InvariantCulture)
                match suffixText with
                | "" -> preturn (FloatValue (value, Double))
                | "f" | "F" -> preturn (FloatValue (value, Float))
                | _ -> fail $"invalid float literal suffix '{suffixText}'"
    withPosition (
        choice [
            radixLiteral "0x" 16 isHex "hex digits"
            radixLiteral "0b" 2 (fun c -> c = '0' || c = '1') "binary digits"
            decimalLiteral
        ] |>> NumberLiteral)

let private commonEscapes = [ 'n', 10; 't', 9; 'r', 13; '0', 0; '\\', int '\\'; '"', int '"' ]

let charLiteralTokenParser : Parser<_> =
    let scalar (codePoint: int) : Parser<int> =
        if codePoint > 0x10FFFF || (codePoint >= 0xD800 && codePoint <= 0xDFFF) then
            fail $"'\\u{{%X{codePoint}}}' is not a Unicode scalar value"
        else preturn codePoint
    let unicodeEscape =
        pchar 'u' >>. between (pchar '{') (pchar '}') (many1SatisfyL isHex "hex digits")
        >>= fun hex ->
            if hex.Length > 6 then fail "unicode escape has more than 6 hex digits"
            else scalar (System.Convert.ToInt32(hex, 16))
    let escape =
        pchar '\\' >>. choice [
            choice (commonEscapes |> List.map (fun (letter, code) -> pchar letter >>% code))
            pchar '\'' >>% int '\''
            unicodeEscape
        ]
    let plain =
        satisfyL (fun c -> c <> '\'' && c <> '\\' && c <> '\n') "a character"
        >>= fun c ->
            if System.Char.IsHighSurrogate c then
                satisfyL System.Char.IsLowSurrogate "low surrogate" |>> fun low -> System.Char.ConvertToUtf32(c, low)
            elif System.Char.IsLowSurrogate c then fail "unpaired surrogate in char literal"
            else preturn (int c)
    withPosition (
        pchar '\'' >>. (escape <|> plain) .>> (pchar '\'' <?> "closing ' of char literal")
        |>> CharacterLiteral)

/// `b"..."` (ADR-0007.1p): one line, ASCII or escapes
let byteStringTokenParser : Parser<_> =
    let isPlain c = System.Char.IsAscii c && c <> '"' && c <> '\\' && c <> '\n' && c <> '\r'
    let plain = satisfy isPlain |>> byte
    let hexByte =
        manyMinMaxSatisfyL 2 2 isHex "two hex digits" |>> fun digits -> System.Convert.ToByte(digits, 16)
    let escapeBody =
        lookAhead anyChar >>= fun letter ->
            match List.tryFind (fst >> (=) letter) commonEscapes with
            | Some (_, code) -> skipAnyChar >>% byte code
            | None when letter = 'x' -> skipAnyChar >>. hexByte
            | None -> failFatally $"unknown escape `\\{letter}` in a byte string; use `\\n \\r \\t \\\\ \\\" \\0` or `\\xHH`"
    let escape = satisfy ((=) '\\') >>. escapeBody
    let nonAscii =
        let surrogatePair = satisfy System.Char.IsHighSurrogate .>>. satisfy System.Char.IsLowSurrogate |>> fun (high, low) -> $"{high}{low}"
        lookAhead (surrogatePair <|> (satisfy (System.Char.IsAscii >> not) |>> string))
        >>= fun text ->
            let escapes = System.Text.Encoding.UTF8.GetBytes text |> Array.map (fun b -> $"\\x%02X{b}") |> String.concat ""
            failFatally $"`{text}` isn't ASCII; in a byte string write its bytes: `{escapes}`"
    let close = satisfy ((=) '"') <|> fail "this byte string isn't closed; it must end with `\"` on the same line"
    withPosition (pstring "b\"" >>. many (choice [ plain; escape; nonAscii ]) .>> close |>> (Array.ofList >> ByteStringLiteral))

let allSpaces : Parser<_> =
  (fun stream ->
    let f = (fun c -> c = ' ')
    let n = stream.SkipCharsOrNewlinesWhile(f, f)
    if false || n <> 0 then Reply(n)
    else Reply(Error, expected "only spaces")
  )

let onlyNSpaces count : Parser<_> =
  (fun stream ->
    if count = 0 then
        printfn "ignoring eating any spaces"
        Reply(())
    else
        let f = (fun c -> c = ' ')
        let n = stream.SkipCharsOrNewlinesWhile(f, f)
        if false || n = count then Reply(())
        else Reply(Error, expected $"%i{count} spaces but got %i{n}")
  )

let (<!>) (p: Parser<_,_>) label : Parser<_,_> =
    fun stream ->
        printfn "%A: Entering %s" stream.Position label
        let reply = p stream
        printfn "%A: Leaving %s (%A)" stream.Position label reply.Status
        reply

let pBranch pLeftCondition (pLeftBranch: Parser<_,_>) pRightBranch : Parser<_,_> =
    fun stream ->
        printfn "%A" (stream.Peek())
        let mutable streamState = stream.State
        let leftBranchResult = (attempt pLeftCondition) stream
        stream.BacktrackTo(&streamState)

        if leftBranchResult.Status = Ok then

            pLeftBranch stream
        else
            pRightBranch stream

let pMatch (branches: (Parser<_,_> * Parser<_,_>) list) : Parser<_,_> =
    fun stream ->
        let rec goingThroughList list =
            match list with
            | (cond, branch) :: tail ->
                let mutable streamState = stream.State
                let condResult = (attempt cond) stream
                stream.BacktrackTo(&streamState)

                if condResult.Status = Error then
                    goingThroughList tail
                elif condResult.Status = Ok then
                    branch stream
                else // this is fatal error happening
                    condResult
            | [] -> Reply(FatalError, messageError "No branches met the parsers listed")

        let reply = goingThroughList branches
        if reply.Status = Error then
            Reply(FatalError, reply.Error)
        else
            reply
