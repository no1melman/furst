module Pipeline

open Types
open Ast
open Lowered

/// Convert an InferType to TypeDefinitions, formatting error with context
let private convertType (context: string) (inferType: TypeInference.InferType) : Result<TypeDefinitions, string> =
    match TypeInference.toTypeDefinition inferType with
    | Ok td -> Ok td
    | Error msg -> Error $"in '{context}': {msg}"

/// Type map: function/binding name → (param types, return type)
/// Body type map: function name → (local binding name → type)
type InferResult = {
    TypeMap: Map<string, TypeDefinitions list * TypeDefinitions>
    BodyTypes: Map<string, Map<string, TypeDefinitions>>
}

/// Convert local env to TypeDefinitions map, ignoring unconvertible entries
let private convertLocalEnv (fnName: string) (localEnv: TypeInference.TypeEnv) (paramNames: Set<string>) (outerNames: Set<string>)
    : Result<Map<string, TypeDefinitions>, string> =
    localEnv |> Map.fold (fun acc name inferType ->
        match acc with
        | Error _ -> acc
        | Ok m ->
            // skip params and outer-scope names — only want body let bindings
            if Set.contains name paramNames || Set.contains name outerNames then Ok m
            else
                match convertType fnName inferType with
                | Ok td -> Ok (Map.add name td m)
                | Error e -> Error e
    ) (Ok Map.empty)

/// Intermediate inference state — keeps InferTypes (not yet converted to TypeDefinitions)
type private FnInferInfo = {
    ParamTypes: TypeInference.InferType list
    ReturnType: TypeInference.InferType
    LocalEnv: TypeInference.TypeEnv
    ParamNames: Set<string>
    OuterNames: Set<string>
}

let [<Literal>] EntryPointName = "main"

/// Run type inference and build type maps.
/// Two-phase: first infer all functions (keeping TVars), then convert to TypeDefinitions.
/// This lets call sites constrain earlier functions' TVars before defaulting to i32.
let inferTypes (ctx: CompileContext) (structs: TypeInference.StructEnv) (nodes: ExpressionNode list) : Result<InferResult, string> =
    TypeInference.resetVars ()

    // Phase 1: infer all function types, accumulating a global substitution
    let inferNode acc (node: ExpressionNode) =
            match acc with
            | Error _ -> acc
            | Ok (fnInfos, globalSubst, env) ->
                match node.Expr with
                | FunctionDefinitionExpression funcDef ->
                    let details = funcDetails funcDef
                    // apply global substitution to env so call sites see solved types
                    let env' = env |> Map.map (fun _ t -> TypeInference.applySubst globalSubst t)
                    match TypeInference.inferFunction structs env' details with
                    | Ok (fnType, substitution, localEnv) ->
                        // entry point must return i32 (C runtime convention)
                        let isEntryPoint = ctx.EntryPoint |> Option.map (fun ep -> ep = details.Identifier) |> Option.defaultValue false
                        // entry point must return i32 — fail if body infers to incompatible type
                        let entryPointError =
                            if isEntryPoint then
                                match fnType with
                                | TypeInference.TFun (_, retType) ->
                                    let applied = TypeInference.applySubst substitution retType
                                    match applied with
                                    | TypeInference.TVar _ | TypeInference.TInt -> None
                                    | other ->
                                        let e : TypeInference.TypeError =
                                            { Message = $"entry point '{details.Identifier}' must return i32"
                                              Expected = TypeInference.TInt
                                              Actual = other
                                              Location = Some node.Location }
                                        Some (TypeInference.formatTypeError e)
                                | _ -> None
                            else None
                        match entryPointError with
                        | Some msg -> Error msg
                        | None ->
                        let substitution =
                            if isEntryPoint then
                                match fnType with
                                | TypeInference.TFun (_, retType) ->
                                    match TypeInference.unify retType TypeInference.TInt with
                                    | Ok mainSubst -> TypeInference.composeSubst mainSubst substitution
                                    | Result.Error _ -> substitution
                                | _ -> substitution
                            else substitution
                        let fnType = if isEntryPoint then TypeInference.applySubst substitution fnType else fnType
                        let localEnv = if isEntryPoint then localEnv |> Map.map (fun _ t -> TypeInference.applySubst substitution t) else localEnv
                        let globalSubst' = TypeInference.composeSubst substitution globalSubst
                        let env'' = Map.add details.Identifier fnType env
                        match fnType with
                        | TypeInference.TFun (paramTypes, returnType) ->
                            let paramNames = details.Parameters |> List.map (fun p -> let (Word w) = p.Name in w) |> Set.ofList
                            let outerNames = env |> Map.toSeq |> Seq.map fst |> Set.ofSeq
                            let info = {
                                ParamTypes = paramTypes
                                ReturnType = returnType
                                LocalEnv = localEnv
                                ParamNames = paramNames
                                OuterNames = outerNames
                            }
                            Ok ((details.Identifier, info) :: fnInfos, globalSubst', env'')
                        | _ -> Ok (fnInfos, globalSubst', env'')
                    | Result.Error e ->
                        let e' = { e with TypeInference.TypeError.Location = Some node.Location }
                        Error (TypeInference.formatTypeError e')
                | LetBindingExpression letBinding ->
                    let env' = env |> Map.map (fun _ t -> TypeInference.applySubst globalSubst t)
                    match TypeInference.infer structs env' node.Expr with
                    | Ok (inferredType, subst) ->
                        let globalSubst' = TypeInference.composeSubst subst globalSubst
                        let env'' = Map.add letBinding.Name inferredType env
                        let info = {
                            ParamTypes = []
                            ReturnType = inferredType
                            LocalEnv = Map.empty
                            ParamNames = Set.empty
                            OuterNames = Set.empty
                        }
                        Ok ((letBinding.Name, info) :: fnInfos, globalSubst', env'')
                    | Result.Error e ->
                        let e' = { e with TypeInference.TypeError.Location = Some node.Location }
                        Error (TypeInference.formatTypeError e')
                | _ -> Ok (fnInfos, globalSubst, env)

    let deferredChecks = ResizeArray<TypeInference.DeferredConstraint * SourceLocation>()
    let phase1 =
        nodes |> List.fold (fun acc node ->
            let result = inferNode acc node
            for deferred in TypeInference.takeDeferred () do
                deferredChecks.Add((deferred, node.Location))
            result
        ) (Ok ([], TypeInference.emptySubst, Map.empty))

    let deferredError (globalSubst: TypeInference.Substitution) =
        deferredChecks
        |> Seq.tryPick (fun (deferred, location) ->
            match TypeInference.checkDeferred globalSubst deferred with
            | Ok () -> None
            | Error e -> Some (TypeInference.formatTypeError { e with Location = Some location }))

    match phase1 with
    | Error e -> Error e
    | Ok (fnInfos, globalSubst, _) ->
        match deferredError globalSubst with
        | Some e -> Error e
        | None ->
        // Phase 2: apply global substitution and convert to TypeDefinitions
        let fnInfos = List.rev fnInfos
        fnInfos |> List.fold (fun acc (name, info) ->
            match acc with
            | Error _ -> acc
            | Ok result ->
                let resolvedParams = info.ParamTypes |> List.map (TypeInference.applySubst globalSubst)
                let resolvedReturn = TypeInference.applySubst globalSubst info.ReturnType
                match resolvedParams |> List.map (convertType name) |> List.fold (fun acc r ->
                    match acc, r with
                    | Error e, _ -> Error e
                    | _, Error e -> Error e
                    | Ok xs, Ok x -> Ok (xs @ [x])) (Ok []) with
                | Error e -> Error e
                | Ok paramTypeDefs ->
                    match convertType name resolvedReturn with
                    | Error e -> Error e
                    | Ok returnTypeDef ->
                        let resolvedLocalEnv = info.LocalEnv |> Map.map (fun _ t -> TypeInference.applySubst globalSubst t)
                        match convertLocalEnv name resolvedLocalEnv info.ParamNames info.OuterNames with
                        | Error e -> Error e
                        | Ok bodyTypes ->
                            let result' = {
                                result with
                                    TypeMap = Map.add name (paramTypeDefs, returnTypeDef) result.TypeMap
                                    BodyTypes = Map.add name bodyTypes result.BodyTypes
                            }
                            Ok result'
        ) (Ok { TypeMap = Map.empty; BodyTypes = Map.empty })

/// Update let binding types in expression bodies using body type map
let rec private applyBodyTypes (bodyTypes: Map<string, TypeDefinitions>) (expr: Expression) : Expression =
    match expr with
    | LetBindingExpression lb ->
        let newType = Map.tryFind lb.Name bodyTypes |> Option.defaultValue lb.Type
        LetBindingExpression { lb with Type = newType; Value = applyBodyTypes bodyTypes lb.Value }
    | OperatorExpression op ->
        OperatorExpression { op with Left = applyBodyTypes bodyTypes op.Left; Right = applyBodyTypes bodyTypes op.Right }
    | FunctionCallExpression call ->
        FunctionCallExpression { call with Arguments = call.Arguments |> List.map (applyBodyTypes bodyTypes) }
    | NegateExpression inner -> NegateExpression (applyBodyTypes bodyTypes inner)
    | UnaryExpression (operator, inner) -> UnaryExpression (operator, applyBodyTypes bodyTypes inner)
    | ConversionExpression (target, inner) -> ConversionExpression (target, applyBodyTypes bodyTypes inner)
    | _ -> expr

/// Apply inferred types to a list of lowered definitions.
/// Replaces Inferred parameter and return types with concrete types from the type map.
/// Also updates let binding types in function bodies.
let private applyInferredTypes (result: InferResult) (defs: TopLevelDef list) : TopLevelDef list =
    defs |> List.map (fun def ->
        match def with
        | TopFunction functionDef ->
            match Map.tryFind functionDef.Name result.TypeMap with
            | Some (paramTypes, returnType) ->
                let updatedParams =
                    if paramTypes.Length = functionDef.Parameters.Length then
                        List.zip functionDef.Parameters paramTypes
                        |> List.map (fun (param, inferredType) -> { param with Type = inferredType })
                    else functionDef.Parameters
                let bodyTypes = Map.tryFind functionDef.Name result.BodyTypes |> Option.defaultValue Map.empty
                let updatedBody = functionDef.Body |> List.map (applyBodyTypes bodyTypes)
                TopFunction { functionDef with ReturnType = returnType; Parameters = updatedParams; Body = updatedBody }
            | None -> def
        | TopStruct _ | TopOpen _ -> def
    )

let private toStructDecl (structDef: LoweredStructDef) : StructResolver.StructDecl =
    let (ModulePath parts) = structDef.ModulePath
    { FullName = SymbolTable.qualifiedKey (parts @ [ structDef.Name ]); Fields = structDef.Fields }

let private toStructInfo (decl: StructResolver.StructDecl) : TypeInference.StructInfo =
    let fields =
        decl.Fields
        |> List.map (fun (name, typeDef) ->
            name, TypeInference.fromTypeDefinition typeDef |> Option.defaultValue (TypeInference.freshVar ()))
    { Name = decl.FullName; Fields = fields }

/// Full lowering pipeline: Resolve structs -> Check -> Lower -> Apply types.
/// `knownStructs` are structs lowered earlier in the same file (other module groups), oldest first.
let lowerWith (knownStructs: LoweredStructDef list) (ctx: CompileContext) (nodes: ExpressionNode list) : Result<TopLevelDef list, string> =
    let known = knownStructs |> List.rev |> List.map toStructDecl
    match StructResolver.resolveNodes known ctx.ModulePath nodes with
    | Error e -> Error e
    | Ok (nodes, structs) ->
        match inferTypes ctx (structs |> List.map toStructInfo) nodes with
        | Error e -> Error e
        | Ok result ->
            nodes
            |> LambdaLifting.liftLambdas ctx.ModulePath
            |> applyInferredTypes result
            |> Ok

let lower (ctx: CompileContext) (nodes: ExpressionNode list) : Result<TopLevelDef list, string> =
    lowerWith [] ctx nodes

/// Build symbol table from lowered defs, check for duplicates
let buildSymbolTable (defs: TopLevelDef list) : Result<SymbolTable.SymbolTable, string> =
    defs |> List.fold (fun tableResult def ->
        match tableResult with
        | Result.Error _ -> tableResult
        | Ok table ->
            match def with
            | TopFunction functionDef ->
                let (ModulePath parts) = functionDef.ModulePath
                let fullPath = parts @ [functionDef.Name]
                SymbolTable.addSymbol fullPath functionDef.Visibility functionDef.Parameters.Length table
            | TopStruct structDef ->
                let (ModulePath parts) = structDef.ModulePath
                let fullPath = parts @ [structDef.Name]
                SymbolTable.addSymbol fullPath Visibility.Public 0 table
            | TopOpen openParts ->
                Ok (SymbolTable.addOpen openParts table)
    ) (Ok SymbolTable.empty)

/// Collect all referenced identifiers from an expression tree
let rec private collectRefs (expr: Expression) : Set<string> =
    match expr with
    | IdentifierExpression name -> Set.singleton name
    | FunctionCallExpression call ->
        let argRefs = call.Arguments |> List.map collectRefs |> Set.unionMany
        Set.add call.FunctionName argRefs
    | OperatorExpression op ->
        Set.union (collectRefs op.Left) (collectRefs op.Right)
    | LetBindingExpression lb ->
        collectRefs lb.Value
    | NegateExpression inner | UnaryExpression (_, inner) | ConversionExpression (_, inner) ->
        collectRefs inner
    | StructConstructExpression construct ->
        construct.Fields |> List.map (snd >> collectRefs) |> Set.unionMany
    | FieldAccessExpression access -> collectRefs access.Target
    | _ -> Set.empty

/// Collect all let-bound names from a function body
let private collectLetBindings (exprs: Expression list) : Set<string> =
    exprs |> List.choose (fun expr ->
        match expr with
        | LetBindingExpression lb -> Some lb.Name
        | _ -> None)
    |> Set.ofList

/// Check for forward references: each def's body can only reference symbols declared before it.
/// Accepts an initial symbol table (e.g. pre-seeded with dependency symbols).
/// Returns Error with location info on first forward reference found.
let checkForwardReferences (initialTable: SymbolTable.SymbolTable) (defs: TopLevelDef list) : Result<SymbolTable.SymbolTable, string> =
    defs |> List.fold (fun state def ->
        match state with
        | Result.Error _ -> state
        | Ok table ->
            // check body refs against current table (only prior defs)
            match def with
            | TopFunction fn ->
                let paramNames = fn.Parameters |> List.map (fun p -> p.Name) |> Set.ofList
                let letBindings = collectLetBindings fn.Body
                let bodyRefs = fn.Body |> List.map collectRefs |> Set.unionMany
                // exclude self-params, let-bound locals, and the function's own name
                let externalRefs = bodyRefs - paramNames - letBindings |> Set.remove fn.Name
                let (ModulePath parts) = fn.ModulePath
                // same-module symbols are reachable by short name
                let tableWithModScope = SymbolTable.addOpen parts table
                let forwardRef =
                    externalRefs |> Set.toList |> List.tryFind (fun name ->
                        SymbolTable.resolveSymbolFrom parts name tableWithModScope |> Option.isNone)
                match forwardRef with
                | Some name ->
                    let (Line line) = fn.Location.StartLine
                    let (Column col) = fn.Location.StartCol
                    Result.Error $"forward reference to undeclared symbol '{name}' in '{fn.Name}' at line {line}, column {col}"
                | None ->
                    let fullPath = parts @ [fn.Name]
                    SymbolTable.addSymbol fullPath fn.Visibility fn.Parameters.Length table
            | TopStruct structDef ->
                let (ModulePath parts) = structDef.ModulePath
                let fullPath = parts @ [structDef.Name]
                SymbolTable.addSymbol fullPath Visibility.Public 0 table
            | TopOpen openParts ->
                Ok (SymbolTable.addOpen openParts table)
    ) (Ok initialTable)

/// Resolve qualified names in lowered function bodies using symbol table + opens
let resolveNames (symTable: SymbolTable.SymbolTable) (defs: TopLevelDef list) : TopLevelDef list =
    let resolveExprFrom (callerMod: string list) =
        let rec resolveExpr (expr: Expression) : Expression =
            match expr with
            | FunctionCallExpression call ->
                let resolvedName =
                    match SymbolTable.resolveSymbolFrom callerMod call.FunctionName symTable with
                    | Some info -> SymbolTable.qualifiedKey info.FullPath
                    | None -> call.FunctionName
                FunctionCallExpression { call with FunctionName = resolvedName; Arguments = call.Arguments |> List.map resolveExpr }
            | IdentifierExpression name ->
                match SymbolTable.resolveSymbolFrom callerMod name symTable with
                | Some info -> IdentifierExpression (SymbolTable.qualifiedKey info.FullPath)
                | None -> expr
            | OperatorExpression op ->
                OperatorExpression { op with Left = resolveExpr op.Left; Right = resolveExpr op.Right }
            | LetBindingExpression lb ->
                LetBindingExpression { lb with Value = resolveExpr lb.Value }
            | NegateExpression inner -> NegateExpression (resolveExpr inner)
            | UnaryExpression (operator, inner) -> UnaryExpression (operator, resolveExpr inner)
            | ConversionExpression (target, inner) -> ConversionExpression (target, resolveExpr inner)
            | StructConstructExpression construct ->
                StructConstructExpression { construct with Fields = construct.Fields |> List.map (fun (name, value) -> name, resolveExpr value) }
            | _ -> expr
        resolveExpr

    defs |> List.map (fun def ->
        match def with
        | TopFunction fn ->
            let (ModulePath parts) = fn.ModulePath
            TopFunction { fn with Body = fn.Body |> List.map (resolveExprFrom parts) }
        | other -> other
    )

let rec private unshadowExpr (shadowed: Set<string>) (expr: Expression) : Expression =
    let recurse = unshadowExpr shadowed
    match expr with
    | ConversionExpression (target, arg) when Set.contains (typeName target) shadowed ->
        FunctionCallExpression { FunctionName = typeName target; Arguments = [ recurse arg ] }
    | ConversionExpression (target, arg) -> ConversionExpression (target, recurse arg)
    | LetBindingExpression lb -> LetBindingExpression { lb with Value = recurse lb.Value }
    | FunctionDefinitionExpression (FunctionDefinition details) ->
        let (BodyExpression body) = details.Body
        FunctionDefinitionExpression (FunctionDefinition { details with Body = BodyExpression (List.map recurse body) })
    | FunctionCallExpression call -> FunctionCallExpression { call with Arguments = List.map recurse call.Arguments }
    | OperatorExpression op -> OperatorExpression { op with Left = recurse op.Left; Right = recurse op.Right }
    | NegateExpression inner -> NegateExpression (recurse inner)
    | UnaryExpression (operator, inner) -> UnaryExpression (operator, recurse inner)
    | StructConstructExpression construct ->
        StructConstructExpression { construct with Fields = construct.Fields |> List.map (fun (name, value) -> name, recurse value) }
    | FieldAccessExpression access -> FieldAccessExpression { access with Target = recurse access.Target }
    | ModuleDeclaration (parts, body) -> ModuleDeclaration (parts, List.map recurse body)
    | IdentifierExpression _ | LiteralExpression _ | StructExpression _ | LibDeclaration _ | OpenDeclaration _ -> expr

/// A user definition named like a primitive type (e.g. `let double x = ...`) shadows the
/// built-in conversion, as in F#. Turns the parser's conversion back into a call for those names.
let unshadowConversions (shadowed: Set<string>) (nodes: ExpressionNode list) : ExpressionNode list =
    if shadowed.IsEmpty then nodes
    else nodes |> List.map (fun node -> { node with Expr = unshadowExpr shadowed node.Expr })
