module Ast

open Types

type CompileError = {
  Message: string
  Line: Line
  Column: Column
  Length: TokenLength
}
with
  static member Empty(message: string) = {
    Message = message
    Line = Line 0L
    Column = Column 0L
    Length = TokenLength 0
  }

type SourceLocation = {
  StartLine: Line
  StartCol: Column
  EndLine: Line
  EndCol: Column
}

type ParameterExpression = { Name: WordToken; Type: TypeDefinitions }

type Operator =
  | Add
  | Subtract
  | Multiply
  | Divide
  | Remainder
  | Equal
  | NotEqual
  | Less
  | Greater
  | LessOrEqual
  | GreaterOrEqual
  | LogicalAnd
  | LogicalOr
  | BitwiseAnd
  | BitwiseOr
  | BitwiseXor
  | ShiftLeft
  | ShiftRight

type UnaryOperator =
  | Not
  | BitwiseNot

type LiteralValue =
  | IntLiteral of int
  | FloatLiteral of float
  | StringLiteral of string
  | BoolLiteral of bool
  | CharLiteral of int
  | SizedIntLiteral of value: bigint * kind: TypeDefinitions
  | Float32Literal of float32
  | UnitLiteral

type Recursion =
  | NonRecursive
  | Recursive
  | AndRecursive

type BodyExpression = BodyExpression of Expression list
  and LetBinding =
    {
      Name: string
      Type: TypeDefinitions
      Value: Expression
    }
  and FunctionCall =
    {
      FunctionName: string
      Arguments: Expression list
    }
  and Operation =
    {
      Left: Expression
      Operator: Operator
      Right: Expression
    }
  and StructDefinition =
    {
      Name: string
      Fields: (string * TypeDefinitions) list
    }
  and StructConstruct =
    {
      TypeName: string
      Fields: (string * Expression) list
    }
  and FieldAccess =
    {
      Target: Expression
      FieldName: string
    }
  and FunctionDetails =
    {
      Identifier: string
      Type: TypeDefinitions
      Parameters: ParameterExpression list
      Body: BodyExpression
      Visibility: Visibility
      Recursion: Recursion
    }
  and IfExpr =
    {
      Condition: Expression
      Then: Expression list
      Else: Expression list
    }
  and FunctionDefinition = FunctionDefinition of FunctionDetails

  and Expression =
    | LetBindingExpression of LetBinding
    | FunctionDefinitionExpression of FunctionDefinition
    | FunctionCallExpression of FunctionCall
    | OperatorExpression of Operation
    | IdentifierExpression of string
    | LiteralExpression of LiteralValue
    | StructExpression of StructDefinition
    | StructConstructExpression of StructConstruct
    | FieldAccessExpression of FieldAccess
    | NegateExpression of Expression
    | UnaryExpression of UnaryOperator * Expression
    | ConversionExpression of target: TypeDefinitions * Expression
    | IfExpression of IfExpr
    | ModuleDeclaration of string list * Expression list
    | LibDeclaration of string list
    | OpenDeclaration of string list

type ExpressionNode = {
  Expr: Expression
  Location: SourceLocation
}


let [<Literal>] IgnoreFunction = "ignore"

let functionDetailsOf (expr: Expression) : FunctionDetails option =
  match expr with
  | FunctionDefinitionExpression (FunctionDefinition details) -> Some details
  | _ -> None

/// Splits a leading `let rec ... and ...` group (or a single item) off the front of a list
let takeRecursiveGroup (detailsOf: 'a -> FunctionDetails option) (items: 'a list) : 'a list * 'a list =
  match items with
  | [] -> [], []
  | first :: rest ->
    match detailsOf first with
    | Some { Recursion = Recursive } ->
      let isAnd item =
        match detailsOf item with
        | Some { Recursion = AndRecursive } -> true
        | _ -> false
      let members = rest |> List.takeWhile isAnd
      first :: members, List.skip members.Length rest
    | _ -> [ first ], rest

let rec groupRecursive (detailsOf: 'a -> FunctionDetails option) (items: 'a list) : 'a list list =
  match takeRecursiveGroup detailsOf items with
  | [], _ -> []
  | group, rest -> group :: groupRecursive detailsOf rest
