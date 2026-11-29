module Types

type TypeDefinitions =
  | I32
  | I64
  | Float
  | Double
  | String
  | Bool
  | I8
  | I16
  | U8
  | U16
  | U32
  | U64
  | Char
  | Unit
  | Inferred
  | UserDefined of string

let primitiveTypeNames : (string * TypeDefinitions) list =
  [ "i8", I8; "i16", I16; "i32", I32; "i64", I64
    "u8", U8; "u16", U16; "u32", U32; "u64", U64
    "float", Float; "double", Double
    "bool", Bool; "char", Char; "string", String; "unit", Unit ]

let tryPrimitiveType (name: string) : TypeDefinitions option =
  primitiveTypeNames |> List.tryFind (fun (n, _) -> n = name) |> Option.map snd

let typeName (typeDef: TypeDefinitions) : string =
  match primitiveTypeNames |> List.tryFind (fun (_, t) -> t = typeDef) with
  | Some (name, _) -> name
  | None ->
    match typeDef with
    | UserDefined name -> name
    | _ -> "inferred"

let integerBits (typeDef: TypeDefinitions) : int option =
  match typeDef with
  | I8 | U8 -> Some 8
  | I16 | U16 -> Some 16
  | I32 | U32 -> Some 32
  | I64 | U64 -> Some 64
  | _ -> None

let isSignedInteger (typeDef: TypeDefinitions) =
  match typeDef with
  | I8 | I16 | I32 | I64 -> true
  | _ -> false

let integerRange (typeDef: TypeDefinitions) : (bigint * bigint) option =
  integerBits typeDef
  |> Option.map (fun bits ->
    if isSignedInteger typeDef then (-(1I <<< (bits - 1)), (1I <<< (bits - 1)) - 1I)
    else (0I, (1I <<< bits) - 1I))

type WordToken = Word of string

type NumberValue =
  | IntValue of value: bigint * kind: TypeDefinitions
  | FloatValue of value: float * kind: TypeDefinitions

type Visibility = Public | Private

type Tokens =
  | Mod
  | Open
  | Lib
  | Private
  | Let
  | Struct
  | OpenBrace
  | ClosedBrace
  | Goto
  | Assignment
  | OpenParen
  | ClosedParen
  | Pipe
  | Addition
  | Subtraction
  | Multiply
  | Slash
  | Percent
  | SemiColonTerminator
  | GreaterThan
  | LessThan
  | LessGreater
  | LessEqual
  | GreaterEqual
  | AmpAmp
  | BarBar
  | AmpAmpAmp
  | BarBarBar
  | HatHatHat
  | TildeTildeTilde
  | LessLessLess
  | GreaterGreaterGreater
  | NotKeyword
  | IfKeyword
  | ThenKeyword
  | ElseKeyword
  | ElifKeyword
  | RecKeyword
  | AndKeyword
  | Match
  | Type
  | TypeDefinition of TypeDefinitions
  | TypeIdentifier
  | Name of WordToken
  | QualifiedName of string list
  | FieldSuffix of string list
  | Parameter of string
  | NumberLiteral of NumberValue
  | BooleanLiteral of bool
  | CharacterLiteral of int
  | OperatorName of string
  | OperatorUse of string
  | NoToken

type Line = Line of int64
type Column = Column of int64
type TokenLength = TokenLength of int

type TokenWithMetadata =
    { Line: Line
      Column: Column
      Length: TokenLength
      Token: Tokens }

type Row =
    { Indent: int
      Expressions: TokenWithMetadata list
      Body: Row list }

type ModulePath = ModulePath of string list

type ProjectType = Executable | Library

type CompileContext = {
    ProjectType: ProjectType
    EntryPoint: string option
    ModulePath: ModulePath
}
