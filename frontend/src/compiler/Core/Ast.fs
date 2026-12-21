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
  | BytesLiteral of byte[]
  | SizedIntLiteral of value: bigint * kind: TypeDefinitions
  | Float32Literal of float32
  | UnitLiteral

type Recursion =
  | NonRecursive
  | Recursive
  | AndRecursive

/// A C function: no body, every type written (ADR-0011)
type ExternFunction =
  {
    Identifier: string
    Symbol: string
    Parameters: ParameterExpression list
    ReturnType: TypeDefinitions
    Visibility: Visibility
  }

type BodyExpression = BodyExpression of ExpressionNode list
  and LetBinding =
    {
      Name: string
      Type: TypeDefinitions
      Value: ExpressionNode
      Visibility: Visibility
    }
  and FunctionCall =
    {
      FunctionName: string
      /// Filled in by inference when the function is generic
      TypeArgs: TypeDefinitions list
      Arguments: ExpressionNode list
    }
  and Operation =
    {
      Left: ExpressionNode
      Operator: Operator
      Right: ExpressionNode
    }
  and StructDefinition =
    {
      Name: string
      Fields: (string * TypeDefinitions) list
      TypeParams: string list
    }
  and StructConstruct =
    {
      TypeName: string
      Fields: (string * ExpressionNode) list
    }
  and FieldAccess =
    {
      Target: ExpressionNode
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
      TypeParams: string list
    }
  and IfExpr =
    {
      Condition: ExpressionNode
      Then: ExpressionNode list
      Else: ExpressionNode list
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
    | ArrayExpression of ExpressionNode list
    | FieldAccessExpression of FieldAccess
    | NegateExpression of ExpressionNode
    | UnaryExpression of UnaryOperator * ExpressionNode
    | ConversionExpression of target: TypeDefinitions * ExpressionNode
    | IfExpression of IfExpr
    | ModuleDeclaration of string list * ExpressionNode list
    | LibDeclaration of string list
    | OpenDeclaration of string list
    | ExternDeclaration of ExternFunction

  and ExpressionNode =
    {
      Expr: Expression
      Location: SourceLocation
    }

let noLocation : SourceLocation =
  { StartLine = Line 0L; StartCol = Column 0L; EndLine = Line 0L; EndCol = Column 0L }

let nodeAt (location: SourceLocation) (expr: Expression) : ExpressionNode =
  { Expr = expr; Location = location }

/// From the start of `first` to the end of `last`
let span (first: SourceLocation) (last: SourceLocation) : SourceLocation =
  { first with EndLine = last.EndLine; EndCol = last.EndCol }

/// Rebuild an expression with `f` applied to each direct child
let mapChildren (f: ExpressionNode -> ExpressionNode) (expr: Expression) : Expression =
  match expr with
  | LetBindingExpression binding -> LetBindingExpression { binding with Value = f binding.Value }
  | FunctionDefinitionExpression (FunctionDefinition details) ->
    let (BodyExpression body) = details.Body
    FunctionDefinitionExpression (FunctionDefinition { details with Body = BodyExpression (List.map f body) })
  | FunctionCallExpression call -> FunctionCallExpression { call with Arguments = List.map f call.Arguments }
  | OperatorExpression operation -> OperatorExpression { operation with Left = f operation.Left; Right = f operation.Right }
  | StructConstructExpression construct ->
    StructConstructExpression { construct with Fields = construct.Fields |> List.map (fun (name, value) -> name, f value) }
  | ArrayExpression elements -> ArrayExpression (List.map f elements)
  | FieldAccessExpression access -> FieldAccessExpression { access with Target = f access.Target }
  | NegateExpression inner -> NegateExpression (f inner)
  | UnaryExpression (operator, inner) -> UnaryExpression (operator, f inner)
  | ConversionExpression (target, inner) -> ConversionExpression (target, f inner)
  | IfExpression ifExpr -> IfExpression { Condition = f ifExpr.Condition; Then = List.map f ifExpr.Then; Else = List.map f ifExpr.Else }
  | ModuleDeclaration (parts, body) -> ModuleDeclaration (parts, List.map f body)
  | IdentifierExpression _ | LiteralExpression _ | StructExpression _ | LibDeclaration _ | OpenDeclaration _ | ExternDeclaration _ -> expr

/// Direct children of an expression, in source order
let children (expr: Expression) : ExpressionNode list =
  match expr with
  | LetBindingExpression binding -> [ binding.Value ]
  | FunctionDefinitionExpression (FunctionDefinition details) ->
    let (BodyExpression body) = details.Body
    body
  | FunctionCallExpression call -> call.Arguments
  | OperatorExpression operation -> [ operation.Left; operation.Right ]
  | StructConstructExpression construct -> construct.Fields |> List.map snd
  | ArrayExpression elements -> elements
  | FieldAccessExpression access -> [ access.Target ]
  | NegateExpression inner | UnaryExpression (_, inner) | ConversionExpression (_, inner) -> [ inner ]
  | IfExpression ifExpr -> ifExpr.Condition :: ifExpr.Then @ ifExpr.Else
  | ModuleDeclaration (_, body) -> body
  | IdentifierExpression _ | LiteralExpression _ | StructExpression _ | LibDeclaration _ | OpenDeclaration _ | ExternDeclaration _ -> []

let [<Literal>] IgnoreFunction = "ignore"

let [<Literal>] Wildcard = "_"

let functionDetailsOf (node: ExpressionNode) : FunctionDetails option =
  match node.Expr with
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
