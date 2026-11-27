/// Resolves struct-related names before inference:
/// - struct declarations are registered under their fully qualified name (module path + name)
/// - type annotations and construction type names are rewritten to fully qualified names
/// - a dotted name whose first segment is a local value (parameter or let-bound) becomes a
///   field access chain; any other dotted name stays a qualified module path
module StructResolver

open Types
open Ast

type StructDecl = {
    FullName: string
    Fields: (string * TypeDefinitions) list
}

type private Scope = {
    ModulePath: string list
    Opens: string list list
    Known: StructDecl list
}

let private qualify (parts: string list) = System.String.Join(".", parts)

let private formatError (loc: SourceLocation) (message: string) =
    let (Line line) = loc.StartLine
    let (Column col) = loc.StartCol
    $"type error: {message} at line {line}, column {col}"

let private resolveStructName (scope: Scope) (name: string) : string option =
    let parts = name.Split('.') |> Array.toList
    (scope.ModulePath @ parts) :: (scope.Opens |> List.map (fun opened -> opened @ parts)) @ [ parts ]
    |> List.map qualify
    |> List.tryFind (fun candidate -> scope.Known |> List.exists (fun s -> s.FullName = candidate))

let private resolveType (scope: Scope) (typeDef: TypeDefinitions) : Result<TypeDefinitions, string> =
    match typeDef with
    | UserDefined name ->
        match resolveStructName scope name with
        | Some fullName -> Ok (UserDefined fullName)
        | None -> Error $"unknown type '{name}'"
    | other -> Ok other

let private sequence (results: Result<'a, string> list) : Result<'a list, string> =
    List.foldBack (fun result acc ->
        match result, acc with
        | Ok x, Ok xs -> Ok (x :: xs)
        | Error e, _ | _, Error e -> Error e) results (Ok [])

let private dottedParts (name: string) = name.Split('.') |> Array.toList

let rec private resolveExpr (scope: Scope) (locals: Set<string>) (expr: Expression) : Result<Expression, string> =
    match expr with
    | IdentifierExpression name ->
        match dottedParts name with
        | head :: (_ :: _ as fields) when Set.contains head locals ->
            fields
            |> List.fold (fun target field -> FieldAccessExpression { Target = target; FieldName = field }) (IdentifierExpression head)
            |> Ok
        | _ -> Ok expr
    | FunctionCallExpression call ->
        match dottedParts call.FunctionName with
        | head :: _ :: _ when Set.contains head locals ->
            Error $"'{call.FunctionName}' is a field access and cannot be called"
        | _ ->
            call.Arguments
            |> List.map (resolveExpr scope locals)
            |> sequence
            |> Result.map (fun args -> FunctionCallExpression { call with Arguments = args })
    | OperatorExpression operation ->
        match resolveExpr scope locals operation.Left, resolveExpr scope locals operation.Right with
        | Ok left, Ok right -> Ok (OperatorExpression { operation with Left = left; Right = right })
        | Error e, _ | _, Error e -> Error e
    | NegateExpression inner ->
        resolveExpr scope locals inner |> Result.map NegateExpression
    | UnaryExpression (operator, inner) ->
        resolveExpr scope locals inner |> Result.map (fun resolved -> UnaryExpression (operator, resolved))
    | ConversionExpression (target, inner) ->
        resolveExpr scope locals inner |> Result.map (fun resolved -> ConversionExpression (target, resolved))
    | LetBindingExpression letBinding ->
        match resolveType scope letBinding.Type, resolveExpr scope locals letBinding.Value with
        | Ok typeDef, Ok value -> Ok (LetBindingExpression { letBinding with Type = typeDef; Value = value })
        | Error e, _ | _, Error e -> Error e
    | StructConstructExpression construct ->
        match resolveStructName scope construct.TypeName with
        | None -> Error $"unknown struct type '{construct.TypeName}'"
        | Some fullName ->
            construct.Fields
            |> List.map (fun (name, value) -> resolveExpr scope locals value |> Result.map (fun v -> name, v))
            |> sequence
            |> Result.map (fun fields -> StructConstructExpression { TypeName = fullName; Fields = fields })
    | FieldAccessExpression access ->
        resolveExpr scope locals access.Target
        |> Result.map (fun target -> FieldAccessExpression { access with Target = target })
    | FunctionDefinitionExpression funcDef ->
        resolveFunction scope locals funcDef |> Result.map FunctionDefinitionExpression
    | IfExpression ifExpr ->
        match resolveExpr scope locals ifExpr.Condition, resolveBody scope locals ifExpr.Then, resolveBody scope locals ifExpr.Else with
        | Ok condition, Ok thenBody, Ok elseBody -> Ok (IfExpression { Condition = condition; Then = thenBody; Else = elseBody })
        | Error e, _, _ | _, Error e, _ | _, _, Error e -> Error e
    | LiteralExpression _ | StructExpression _ | ModuleDeclaration _ | LibDeclaration _ | OpenDeclaration _ ->
        Ok expr

and private resolveBody (scope: Scope) (locals: Set<string>) (body: Expression list) : Result<Expression list, string> =
    let folder acc expr =
        match acc with
        | Error e -> Error e
        | Ok (resolved, currentLocals) ->
            match resolveExpr scope currentLocals expr with
            | Error e -> Error e
            | Ok resolvedExpr ->
                let nextLocals =
                    match resolvedExpr with
                    | LetBindingExpression letBinding -> Set.add letBinding.Name currentLocals
                    | FunctionDefinitionExpression (FunctionDefinition details) -> Set.remove details.Identifier currentLocals
                    | _ -> currentLocals
                Ok (resolvedExpr :: resolved, nextLocals)
    body
    |> List.fold folder (Ok ([], locals))
    |> Result.map (fst >> List.rev)

and private resolveFunction (scope: Scope) (outerLocals: Set<string>) (FunctionDefinition details) : Result<FunctionDefinition, string> =
    let parameters =
        details.Parameters
        |> List.map (fun param -> resolveType scope param.Type |> Result.map (fun t -> { param with Type = t }))
        |> sequence
    let locals =
        details.Parameters
        |> List.fold (fun acc param -> let (Word word) = param.Name in Set.add word acc) outerLocals
    let (BodyExpression body) = details.Body
    match parameters, resolveType scope details.Type, resolveBody scope locals body with
    | Ok ps, Ok returnType, Ok resolvedBody ->
        Ok (FunctionDefinition { details with Parameters = ps; Type = returnType; Body = BodyExpression resolvedBody })
    | Error e, _, _ | _, Error e, _ | _, _, Error e -> Error $"in '{details.Identifier}': {e}"

let private declareStruct (scope: Scope) (structDef: StructDefinition) : Result<StructDefinition * StructDecl, string> =
    let fullName = qualify (scope.ModulePath @ [ structDef.Name ])
    let duplicateField =
        structDef.Fields |> List.countBy fst |> List.tryFind (fun (_, count) -> count > 1)
    if scope.Known |> List.exists (fun s -> s.FullName = fullName) then
        Error $"duplicate struct '{structDef.Name}'"
    else
        match duplicateField with
        | Some (field, _) -> Error $"duplicate field '{field}' in struct '{structDef.Name}'"
        | None ->
            structDef.Fields
            |> List.map (fun (name, typeDef) ->
                match typeDef with
                | UserDefined n when n = structDef.Name || n = fullName ->
                    Error $"struct '{structDef.Name}' cannot contain itself by value (field '{name}')"
                | _ -> resolveType scope typeDef |> Result.map (fun t -> name, t))
            |> sequence
            |> Result.map (fun fields ->
                { structDef with Fields = fields }, { FullName = fullName; Fields = fields })

/// Resolve struct names in a group of nodes sharing one module path.
/// `known` holds structs declared earlier (most recent first); the result includes them.
let resolveNodes (known: StructDecl list) (ModulePath modulePath) (nodes: ExpressionNode list)
    : Result<ExpressionNode list * StructDecl list, string> =
    let opens = nodes |> List.choose (fun node -> match node.Expr with OpenDeclaration parts -> Some parts | _ -> None)
    let folder acc (node: ExpressionNode) =
        match acc with
        | Error e -> Error e
        | Ok (resolved, structs) ->
            let scope = { ModulePath = modulePath; Opens = opens; Known = structs }
            let result =
                match node.Expr with
                | StructExpression structDef ->
                    declareStruct scope structDef
                    |> Result.map (fun (def, decl) -> StructExpression def, decl :: structs)
                | expr -> resolveExpr scope Set.empty expr |> Result.map (fun e -> e, structs)
            match result with
            | Ok (expr, structs') -> Ok ({ node with Expr = expr } :: resolved, structs')
            | Error e -> Error (formatError node.Location e)
    nodes
    |> List.fold folder (Ok ([], known))
    |> Result.map (fun (resolved, structs) -> List.rev resolved, structs)
