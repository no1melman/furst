module FsoWriter

open System
open System.IO
open Types
open Ast
open Lowered

// -- Type mapping --

let private makeBuiltin (kind: Furst.BuiltinType.Types.Kind) =
    let builtin = Furst.BuiltinType()
    builtin.Kind <- kind
    builtin

let private builtinKind (typeDef: TypeDefinitions) : Furst.BuiltinType.Types.Kind =
    match typeDef with
    | I32 -> Furst.BuiltinType.Types.Kind.I32
    | I64 -> Furst.BuiltinType.Types.Kind.I64
    | Float -> Furst.BuiltinType.Types.Kind.Float
    | Double -> Furst.BuiltinType.Types.Kind.Double
    | String -> Furst.BuiltinType.Types.Kind.String
    | Bool -> Furst.BuiltinType.Types.Kind.Bool
    | I8 -> Furst.BuiltinType.Types.Kind.I8
    | I16 -> Furst.BuiltinType.Types.Kind.I16
    | U8 -> Furst.BuiltinType.Types.Kind.U8
    | U16 -> Furst.BuiltinType.Types.Kind.U16
    | U32 -> Furst.BuiltinType.Types.Kind.U32
    | U64 -> Furst.BuiltinType.Types.Kind.U64
    | Char -> Furst.BuiltinType.Types.Kind.Char
    | Unit -> Furst.BuiltinType.Types.Kind.Void
    | Applied (UserDefined RawPtrType, _) -> Furst.BuiltinType.Types.Kind.RawPtr
    | Applied (UserDefined SliceType, _) -> Furst.BuiltinType.Types.Kind.Slice
    | Inferred | UserDefined _ -> Furst.BuiltinType.Types.Kind.I32
    | TypeParam _ | Size _ | Applied _ | FixedArray _ -> invalidOp $"internal compiler error: generic type '{typeName typeDef}' reached the .fso writer"

let rec private mapType (typeDef: TypeDefinitions) : Furst.TypeRef =
    let typeRef = Furst.TypeRef()
    match typeDef with
    | UserDefined name -> typeRef.UserDefined <- name
    | FixedArray (element, Size size) -> typeRef.Array <- Furst.ArrayType(Element = mapType element, Size = size)
    | _ -> typeRef.Builtin <- makeBuiltin (builtinKind typeDef)
    typeRef

let private mapSourceLoc (loc: Ast.SourceLocation) : Furst.SourceLocation =
    let (Line startLine) = loc.StartLine
    let (Column startCol) = loc.StartCol
    let (Line endLine) = loc.EndLine
    let (Column endCol) = loc.EndCol
    let sourceLoc = Furst.SourceLocation()
    sourceLoc.StartLine <- startLine
    sourceLoc.StartCol <- startCol
    sourceLoc.EndLine <- endLine
    sourceLoc.EndCol <- endCol
    sourceLoc

// -- Expression mapping --

let private mapOperator (operator: Ast.Operator) : Furst.Operator =
    match operator with
    | Add -> Furst.Operator.OpAdd
    | Subtract -> Furst.Operator.OpSubtract
    | Multiply -> Furst.Operator.OpMultiply
    | Divide -> Furst.Operator.OpDivide
    | Remainder -> Furst.Operator.OpRemainder
    | Equal -> Furst.Operator.OpEq
    | NotEqual -> Furst.Operator.OpNe
    | Less -> Furst.Operator.OpLt
    | Greater -> Furst.Operator.OpGt
    | LessOrEqual -> Furst.Operator.OpLe
    | GreaterOrEqual -> Furst.Operator.OpGe
    | LogicalAnd -> Furst.Operator.OpAnd
    | LogicalOr -> Furst.Operator.OpOr
    | BitwiseAnd -> Furst.Operator.OpBand
    | BitwiseOr -> Furst.Operator.OpBor
    | BitwiseXor -> Furst.Operator.OpBxor
    | ShiftLeft -> Furst.Operator.OpShl
    | ShiftRight -> Furst.Operator.OpShr

let private isBoolResult (operator: Ast.Operator) =
    match operator with
    | Equal | NotEqual | Less | Greater | LessOrEqual | GreaterOrEqual | LogicalAnd | LogicalOr -> true
    | _ -> false

let private literalType (lit: LiteralValue) : TypeDefinitions =
    match lit with
    | IntLiteral _ -> I32
    | FloatLiteral _ -> Double
    | StringLiteral _ -> String
    | BoolLiteral _ -> Bool
    | CharLiteral _ -> Char
    | BytesLiteral _ -> sliceOf U8
    | SizedIntLiteral (_, kind) -> kind
    | Float32Literal _ -> Float
    | UnitLiteral -> Unit

/// Fully qualified struct name -> fields in declaration order
type private StructFields = Map<string, (string * TypeDefinitions) list>

let private isBuiltinIgnore (typeEnv: Map<string, TypeDefinitions>) (call: FunctionCall) =
    call.FunctionName = IgnoreFunction && call.Arguments.Length = 1 && not (Map.containsKey IgnoreFunction typeEnv)

let private (|PointerCall|_|) (call: FunctionCall) =
    Intrinsics.tryPointerOperation call.FunctionName |> Option.map (fun operation -> operation, call.TypeArgs)

let private (|SliceCall|_|) (call: FunctionCall) =
    Intrinsics.trySliceOperation call.FunctionName |> Option.map (fun operation -> operation, call.TypeArgs)

let private (|ArrayCall|_|) (call: FunctionCall) =
    Intrinsics.tryArrayOperation call.FunctionName |> Option.map (fun operation -> operation, call.TypeArgs)

let private mapSliceOperation (operation: Intrinsics.SliceOperation) =
    match operation with
    | Intrinsics.Length -> Furst.SliceOperation.Types.Kind.Length
    | Intrinsics.Pointer -> Furst.SliceOperation.Types.Kind.Pointer
    | Intrinsics.ItemOr -> Furst.SliceOperation.Types.Kind.ItemOr
    | Intrinsics.OfArray -> Furst.SliceOperation.Types.Kind.OfArray
    | Intrinsics.Clamp -> Furst.SliceOperation.Types.Kind.Clamp

let private mapPointerOperation (operation: Intrinsics.PointerOperation) =
    match operation with
    | Intrinsics.NullPointer -> Furst.PointerOperation.Types.Kind.NullPointer
    | Intrinsics.IsNull -> Furst.PointerOperation.Types.Kind.IsNull
    | Intrinsics.Offset -> Furst.PointerOperation.Types.Kind.Offset
    | Intrinsics.Read -> Furst.PointerOperation.Types.Kind.Read
    | Intrinsics.Write -> Furst.PointerOperation.Types.Kind.Write
    | Intrinsics.Cast -> Furst.PointerOperation.Types.Kind.Cast
    | Intrinsics.SizeOf -> Furst.PointerOperation.Types.Kind.SizeOf

let private typeOfName (typeEnv: Map<string, TypeDefinitions>) (name: string) : TypeDefinitions =
    match Map.tryFind name typeEnv with
    | Some typeDef -> typeDef
    | None -> invalidOp $"internal compiler error: '{name}' reached the .fso writer without a type"

/// Resolve the TypeDefinitions of an expression from context
let rec private resolveExprType (structs: StructFields) (typeEnv: Map<string, TypeDefinitions>) (node: ExpressionNode) : TypeDefinitions =
    match node.Expr with
    | LiteralExpression lit -> literalType lit
    | IdentifierExpression name -> typeOfName typeEnv name
    | OperatorExpression op when isBoolResult op.Operator -> Bool
    | OperatorExpression op -> resolveExprType structs typeEnv op.Left
    | LetBindingExpression lb -> if lb.Type <> Inferred then lb.Type else resolveExprType structs typeEnv lb.Value
    | FunctionCallExpression call when isBuiltinIgnore typeEnv call -> Unit
    | FunctionCallExpression (PointerCall (operation, typeArgs)) ->
        Intrinsics.returnTypeOf (Intrinsics.pointerSignature operation) typeArgs
    | FunctionCallExpression (SliceCall (operation, typeArgs)) ->
        Intrinsics.returnTypeOf (Intrinsics.sliceSignature operation) typeArgs
    | FunctionCallExpression (ArrayCall (operation, typeArgs)) ->
        Intrinsics.returnTypeOf (Intrinsics.arraySignature operation) typeArgs
    | FunctionCallExpression call -> typeOfName typeEnv call.FunctionName
    | NegateExpression inner -> resolveExprType structs typeEnv inner
    | UnaryExpression (Not, _) -> Bool
    | UnaryExpression (BitwiseNot, inner) -> resolveExprType structs typeEnv inner
    | ConversionExpression (target, _) -> target
    | StructConstructExpression construct -> UserDefined construct.TypeName
    | ArrayExpression elements -> arrayOf (resolveExprType structs typeEnv elements.Head) (int64 elements.Length)
    | FieldAccessExpression access ->
        match resolveExprType structs typeEnv access.Target with
        | UserDefined name ->
            Map.tryFind name structs
            |> Option.bind (List.tryFind (fun (fieldName, _) -> fieldName = access.FieldName))
            |> Option.map snd
            |> Option.defaultValue I32
        | _ -> I32
    | IfExpression { Else = [] } -> Unit
    | IfExpression ifExpr -> resolveBodyType structs typeEnv ifExpr.Then
    | _ -> I32

and private bindLet (structs: StructFields) (typeEnv: Map<string, TypeDefinitions>) (node: ExpressionNode) =
    match node.Expr with
    | LetBindingExpression lb -> Map.add lb.Name (resolveExprType structs typeEnv node) typeEnv
    | _ -> typeEnv

and private resolveBodyType (structs: StructFields) (typeEnv: Map<string, TypeDefinitions>) (body: ExpressionNode list) : TypeDefinitions =
    let rec loop env exprs =
        match exprs with
        | [] -> I32
        | [ last ] -> resolveExprType structs env last
        | expr :: rest -> loop (bindLet structs env expr) rest
    loop typeEnv body

let rec private mapExpr (structs: StructFields) (typeEnv: Map<string, TypeDefinitions>) (node: ExpressionNode) : Furst.Expression =
    let protoExpr = Furst.Expression()
    match node.Expr with
    | FunctionCallExpression call when isBuiltinIgnore typeEnv call ->
        let conversion = Furst.Conversion()
        conversion.Target <- mapType Unit
        conversion.Operand <- mapExpr structs typeEnv call.Arguments.Head
        protoExpr.Conversion <- conversion
        protoExpr.ResolvedType <- mapType Unit

    | IfExpression ifExpr ->
        let protoIf = Furst.IfExpression()
        protoIf.Condition <- mapExpr structs typeEnv ifExpr.Condition
        protoIf.ThenBody.AddRange(mapBody structs typeEnv ifExpr.Then)
        protoIf.ElseBody.AddRange(mapBody structs typeEnv ifExpr.Else)
        protoExpr.IfExpr <- protoIf
        protoExpr.ResolvedType <- mapType (resolveExprType structs typeEnv node)

    | LiteralExpression UnitLiteral ->
        protoExpr.Unit <- Furst.Unit()
        protoExpr.ResolvedType <- mapType Unit

    | LetBindingExpression letBinding ->
        let protoLetBinding = Furst.LetBinding()
        protoLetBinding.Name <- letBinding.Name
        let letType = resolveExprType structs typeEnv node
        protoLetBinding.Type <- mapType letType
        protoLetBinding.Value <- mapExpr structs typeEnv letBinding.Value
        protoExpr.LetBinding <- protoLetBinding
        protoExpr.ResolvedType <- mapType letType

    | FunctionCallExpression (PointerCall (operation, typeArgs) as call) ->
        let pointer = Furst.PointerOperation()
        pointer.Op <- mapPointerOperation operation
        pointer.Pointee <- mapType typeArgs.Head
        pointer.Arguments.AddRange(call.Arguments |> List.map (mapExpr structs typeEnv))
        protoExpr.PointerOperation <- pointer
        protoExpr.ResolvedType <- mapType (resolveExprType structs typeEnv node)

    | FunctionCallExpression (SliceCall (operation, typeArgs) as call) ->
        let slice = Furst.SliceOperation()
        slice.Op <- mapSliceOperation operation
        slice.Element <- mapType typeArgs.Head
        slice.Arguments.AddRange(call.Arguments |> List.map (mapExpr structs typeEnv))
        protoExpr.SliceOperation <- slice
        protoExpr.ResolvedType <- mapType (resolveExprType structs typeEnv node)

    | FunctionCallExpression (ArrayCall (Intrinsics.Fill, _) as call) ->
        protoExpr.ArrayFill <- Furst.ArrayFill(Value = mapExpr structs typeEnv call.Arguments.Head)
        protoExpr.ResolvedType <- mapType (resolveExprType structs typeEnv node)

    | FunctionCallExpression functionCall ->
        let protoFunctionCall = Furst.FunctionCall()
        protoFunctionCall.Name <- functionCall.FunctionName
        for arg in functionCall.Arguments do
            protoFunctionCall.Arguments.Add(mapExpr structs typeEnv arg)
        protoExpr.FunctionCall <- protoFunctionCall
        protoExpr.ResolvedType <- mapType (resolveExprType structs typeEnv node)

    | OperatorExpression operation ->
        let protoOperation = Furst.Operation()
        protoOperation.Left <- mapExpr structs typeEnv operation.Left
        protoOperation.Op <- mapOperator operation.Operator
        protoOperation.Right <- mapExpr structs typeEnv operation.Right
        protoExpr.Operation <- protoOperation
        protoExpr.ResolvedType <- mapType (resolveExprType structs typeEnv node)

    | IdentifierExpression name ->
        protoExpr.Identifier <- name
        protoExpr.ResolvedType <- mapType (resolveExprType structs typeEnv node)

    | LiteralExpression lit ->
        let protoLiteral = Furst.LiteralValue()
        match lit with
        | IntLiteral i -> protoLiteral.IntLiteral <- i
        | FloatLiteral f -> protoLiteral.FloatLiteral <- f
        | StringLiteral s -> protoLiteral.StringLiteral <- s
        | BoolLiteral b -> protoLiteral.BoolLiteral <- b
        | CharLiteral c -> protoLiteral.CharLiteral <- uint32 c
        | BytesLiteral bytes -> protoLiteral.BytesLiteral <- Google.Protobuf.ByteString.CopyFrom bytes
        | Float32Literal f -> protoLiteral.FloatLiteral <- float f
        | SizedIntLiteral (value, kind) when isSignedInteger kind -> protoLiteral.Int64Literal <- int64 value
        | SizedIntLiteral (value, _) -> protoLiteral.Uint64Literal <- uint64 value
        | UnitLiteral -> ()
        protoExpr.Literal <- protoLiteral
        protoExpr.ResolvedType <- mapType (literalType lit)

    | NegateExpression inner ->
        protoExpr.Unary <- mapUnary structs typeEnv Furst.UnaryOperation.Types.Kind.Negate inner
        protoExpr.ResolvedType <- mapType (resolveExprType structs typeEnv node)

    | UnaryExpression (operator, inner) ->
        let kind =
            match operator with
            | Not -> Furst.UnaryOperation.Types.Kind.Not
            | BitwiseNot -> Furst.UnaryOperation.Types.Kind.BitwiseNot
        protoExpr.Unary <- mapUnary structs typeEnv kind inner
        protoExpr.ResolvedType <- mapType (resolveExprType structs typeEnv node)

    | ConversionExpression (target, inner) ->
        let conversion = Furst.Conversion()
        conversion.Target <- mapType target
        conversion.Operand <- mapExpr structs typeEnv inner
        protoExpr.Conversion <- conversion
        protoExpr.ResolvedType <- mapType target

    | StructConstructExpression construct ->
        let protoConstruct = Furst.StructConstruct()
        protoConstruct.StructName <- construct.TypeName
        for (name, value) in construct.Fields do
            let protoField = Furst.StructFieldInit()
            protoField.Name <- name
            protoField.Value <- mapExpr structs typeEnv value
            protoConstruct.Fields.Add(protoField)
        protoExpr.StructConstruct <- protoConstruct
        protoExpr.ResolvedType <- mapType (resolveExprType structs typeEnv node)

    | ArrayExpression elements ->
        let construct = Furst.ArrayConstruct()
        construct.Elements.AddRange(elements |> List.map (mapExpr structs typeEnv))
        protoExpr.ArrayConstruct <- construct
        protoExpr.ResolvedType <- mapType (resolveExprType structs typeEnv node)

    | FieldAccessExpression access ->
        let protoAccess = Furst.FieldAccess()
        protoAccess.Target <- mapExpr structs typeEnv access.Target
        protoAccess.FieldName <- access.FieldName
        protoExpr.FieldAccess <- protoAccess
        protoExpr.ResolvedType <- mapType (resolveExprType structs typeEnv node)

    | FunctionDefinitionExpression _ ->
        protoExpr.Identifier <- "<error:unlowered-function>"
        protoExpr.ResolvedType <- mapType Inferred

    | StructExpression _ ->
        protoExpr.Identifier <- "<error:unlowered-struct>"
        protoExpr.ResolvedType <- mapType Inferred

    | ModuleDeclaration _ ->
        protoExpr.Identifier <- "<error:unlowered-mod>"
        protoExpr.ResolvedType <- mapType Inferred

    | LibDeclaration _ ->
        protoExpr.Identifier <- "<error:unlowered-lib>"
        protoExpr.ResolvedType <- mapType Inferred

    | OpenDeclaration _ ->
        protoExpr.Identifier <- "<error:unlowered-open>"
        protoExpr.ResolvedType <- mapType Inferred

    | ExternDeclaration _ ->
        protoExpr.Identifier <- "<error:unlowered-extern>"
        protoExpr.ResolvedType <- mapType Inferred
    protoExpr.Location <- mapSourceLoc node.Location
    protoExpr

and private mapBody (structs: StructFields) (typeEnv: Map<string, TypeDefinitions>) (body: ExpressionNode list) : Furst.Expression list =
    body
    |> List.mapFold (fun env expr -> mapExpr structs env expr, bindLet structs env expr) typeEnv
    |> fst

and private mapUnary (structs: StructFields) (typeEnv: Map<string, TypeDefinitions>) (kind: Furst.UnaryOperation.Types.Kind) (operand: ExpressionNode) : Furst.UnaryOperation =
    let unary = Furst.UnaryOperation()
    unary.Op <- kind
    unary.Operand <- mapExpr structs typeEnv operand
    unary

// -- Top-level mapping --

let private mapFunctionDef (structs: StructFields) (globalTypes: Map<string, TypeDefinitions>) (functionDef: LoweredFunctionDef) : Furst.FunctionDef =
    let localTypes =
        functionDef.Parameters
        |> List.fold (fun m p -> Map.add p.Name p.Type m) globalTypes
    let protoFuncDef = Furst.FunctionDef()
    protoFuncDef.Name <- functionDef.Name
    protoFuncDef.ReturnType <- mapType functionDef.ReturnType
    for param in functionDef.Parameters do
        let protoParam = Furst.Parameter()
        protoParam.Name <- param.Name
        protoParam.Type <- mapType param.Type
        protoFuncDef.Parameters.Add(protoParam)
    protoFuncDef.Body.AddRange(mapBody structs localTypes functionDef.Body)
    protoFuncDef.Location <- mapSourceLoc functionDef.Location
    let (ModulePath parts) = functionDef.ModulePath
    for part in parts do
        protoFuncDef.ModulePath.Add(part)
    protoFuncDef.IsPrivate <- (functionDef.Visibility = Visibility.Private)
    protoFuncDef

let private mapExternDef (externDef: LoweredExternDef) : Furst.ExternDef =
    let protoExternDef = Furst.ExternDef()
    protoExternDef.Name <- externDef.Name
    protoExternDef.Symbol <- externDef.Symbol
    protoExternDef.ReturnType <- mapType externDef.ReturnType
    for param in externDef.Parameters do
        let protoParam = Furst.Parameter()
        protoParam.Name <- param.Name
        protoParam.Type <- mapType param.Type
        protoExternDef.Parameters.Add(protoParam)
    protoExternDef.Location <- mapSourceLoc externDef.Location
    let (ModulePath parts) = externDef.ModulePath
    protoExternDef.ModulePath.AddRange parts
    protoExternDef

let private mapStructDef (structDef: LoweredStructDef) : Furst.StructDef =
    let protoStructDef = Furst.StructDef()
    protoStructDef.Name <- structDef.Name
    for (fieldName, fieldType) in structDef.Fields do
        let protoParam = Furst.Parameter()
        protoParam.Name <- fieldName
        protoParam.Type <- mapType fieldType
        protoStructDef.Fields.Add(protoParam)
    protoStructDef.Location <- mapSourceLoc structDef.Location
    let (ModulePath parts) = structDef.ModulePath
    for part in parts do
        protoStructDef.ModulePath.Add(part)
    protoStructDef

// -- FSO file writing --

let private fsoMagic = [| byte 'F'; byte 'S'; byte 'O'; 0uy |]
let private fsoVersion = BitConverter.GetBytes(1us)
let private fsoReserved = [| 0uy; 0uy |]

/// `dependencyTypes`: what each function of a dependency returns, by full name
let writeFso (outputPath: string) (sourceFile: string) (dependencyTypes: Map<string, TypeDefinitions>) (defs: TopLevelDef list) : unit =
    let globalTypes =
        defs |> List.fold (fun m def ->
            match def with
            | TopFunction fn ->
                let (ModulePath parts) = fn.ModulePath
                Map.add (String.Join(".", parts @ [ fn.Name ])) fn.ReturnType m
            | TopExtern ext ->
                let (ModulePath parts) = ext.ModulePath
                Map.add (String.Join(".", parts @ [ ext.Name ])) ext.ReturnType m
            | _ -> m
        ) dependencyTypes

    let structs : StructFields =
        defs |> List.fold (fun m def ->
            match def with
            | TopStruct s ->
                let (ModulePath parts) = s.ModulePath
                Map.add (String.Join(".", parts @ [ s.Name ])) s.Fields m
            | _ -> m
        ) Map.empty

    let furstModule = Furst.FurstModule()
    furstModule.SourceFile <- sourceFile

    for def in defs do
        let topLevel = Furst.TopLevel()
        match def with
        | TopFunction functionDef -> topLevel.Function <- mapFunctionDef structs globalTypes functionDef
        | TopExtern externDef -> topLevel.ExternDef <- mapExternDef externDef
        | TopStruct structDef -> topLevel.StructDef <- mapStructDef structDef
        furstModule.Definitions.Add(topLevel)

    use fileStream = File.Create(outputPath)
    fileStream.Write(fsoMagic, 0, 4)
    fileStream.Write(fsoVersion, 0, 2)
    fileStream.Write(fsoReserved, 0, 2)
    use codedOutput = new Google.Protobuf.CodedOutputStream(fileStream, true)
    furstModule.WriteTo(codedOutput)
