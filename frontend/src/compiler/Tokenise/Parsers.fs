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
let recWordTokenParser : Parser<_> = withPosition (keyword "rec" >>% RecKeyword)
let andWordTokenParser : Parser<_> = withPosition (keyword "and" >>% AndKeyword)
let structWordTokenParser : Parser<_> = withPosition (keyword "struct" <?> "Expecting struct" >>% Struct)
let openBracesTokenParser : Parser<_> = withPosition (pstring "{" >>% OpenBrace)
let closedBracesTokenParser : Parser<_> = withPosition (pstring "}" >>% ClosedBrace)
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
let typeChoicesTokenParser : Parser<_> =
    withPosition (sepBy1 wordParser (pchar '.') |>> fun parts ->
        match parts with
        | [ word ] ->
            match tryPrimitiveType word with
            | Some primitive -> TypeDefinition primitive
            | None -> TypeDefinition (UserDefined word)
        | _ -> TypeDefinition (UserDefined (String.concat "." parts)))
let typeIdentifierTokenParser : Parser<_> = withPosition (pchar ':' >>% TypeIdentifier)

let isOperatorSymbolChar c = c = '|' || c = '>' || c = '<' || c = '+' || c = '-' || c = '*'

let private symbolCharToWord (c: char) : string =
    match c with
    | '|' -> "pipe"
    | '>' -> "gt"
    | '<' -> "lt"
    | '+' -> "add"
    | '-' -> "sub"
    | '*' -> "mul"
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
            pchar 'n' >>% 10
            pchar 't' >>% 9
            pchar 'r' >>% 13
            pchar '0' >>% 0
            pchar '\\' >>% int '\\'
            pchar '\'' >>% int '\''
            pchar '"' >>% int '"'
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
