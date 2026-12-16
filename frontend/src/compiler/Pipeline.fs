module Pipeline

open Types
open Ast
open Lowered

let private formatLocation (location: SourceLocation) =
    let (Line line) = location.StartLine
    let (Column col) = location.StartCol
    $"line {line}, column {col}"

/// Convert an InferType to TypeDefinitions, formatting error with context
let private convertType (context: string) (inferType: TypeInference.InferType) : Result<TypeDefinitions, string> =
    match TypeInference.toTypeDefinition inferType with
    | Ok td -> Ok td
    | Error msg -> Error $"in '{context}': {msg}"

/// Type map: function/binding name → (param types, return type)
/// Body type map: function name → (name visible in its body → type), for captured variables
/// Let types: each let binding's type, keyed by the binding's location
/// Call type args: the type arguments of each call to a generic function, keyed by the call's location
type InferResult = {
    TypeMap: Map<string, TypeDefinitions list * TypeDefinitions>
    BodyTypes: Map<string, Map<string, TypeDefinitions>>
    LetTypes: Map<SourceLocation, TypeDefinitions>
    CallTypeArgs: Map<SourceLocation, TypeDefinitions list>
}

/// Convert local env to TypeDefinitions map, ignoring unconvertible entries
let private convertLocalEnv (fnName: string) (localEnv: TypeInference.TypeEnv) (paramNames: Set<string>) (outerNames: Set<string>)
    : Result<Map<string, TypeDefinitions>, string> =
    localEnv |> Map.fold (fun acc name inferType ->
        match acc with
        | Error _ -> acc
        | Ok m ->
            // skip params and outer-scope names — only want body let bindings
            match inferType with
            | _ when Set.contains name paramNames || Set.contains name outerNames -> Ok m
            | TypeInference.TFun (_ :: _, _) | TypeInference.TGeneric _ -> Ok m
            | _ ->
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

/// A function declared outside the nodes being lowered: in an earlier file, an earlier module group, or a dependency
type External = {
    Path: string list
    Visibility: Visibility
    Type: TypeInference.InferType
}

/// What lowering can see beyond its own nodes, oldest first
type Known = {
    Structs: LoweredStructDef list
    Functions: External list
    Opens: string list list
}

let noneKnown = { Structs = []; Functions = []; Opens = [] }

/// A zero-parameter function is a top-level constant: its name has the value's type, as in `inferNode`
let signatureType (paramTypes: TypeInference.InferType list) (returnType: TypeInference.InferType) =
    match paramTypes with
    | [] -> returnType
    | _ -> TypeInference.TFun (paramTypes, returnType)

let private writtenSignature (paramTypes: TypeDefinitions list) (returnType: TypeDefinitions) : TypeInference.InferType option =
    let paramTypes = paramTypes |> List.map TypeInference.fromTypeDefinition
    match TypeInference.fromTypeDefinition returnType with
    | Some returnType when paramTypes |> List.forall Option.isSome -> Some (signatureType (List.choose id paramTypes) returnType)
    | _ -> None

let intrinsics : External list =
    let intrinsic signatureOf (path, operation) =
        { Path = path; Visibility = Visibility.Public; Type = TypeInference.TGeneric (signatureOf operation) }
    List.map (intrinsic Intrinsics.pointerSignature) Intrinsics.pointerOperations
    @ List.map (intrinsic Intrinsics.sliceSignature) Intrinsics.sliceOperations
    @ List.map (intrinsic Intrinsics.arraySignature) Intrinsics.arrayOperations

let externalOf (def: TopLevelDef) : External option =
    let external (ModulePath parts) name visibility (parameters: LoweredParam list) returnType =
        writtenSignature (parameters |> List.map _.Type) returnType
        |> Option.map (fun signature -> { Path = parts @ [ name ]; Visibility = visibility; Type = signature })
    match def with
    | TopFunction fn when not (fn.Name.Contains '$') -> external fn.ModulePath fn.Name fn.Visibility fn.Parameters fn.ReturnType
    | TopExtern ext -> external ext.ModulePath ext.Name ext.Visibility ext.Parameters ext.ReturnType
    | TopFunction _ | TopStruct _ -> None

/// Externals by every name they can be called by here. When a name fits several, a full path beats this module,
/// which beats the opens, and a later open beats an earlier one; `scopeOf` ranks them the same way.
let private visibleExternals (ModulePath modulePath) (opens: string list list) (externals: External list) : TypeInference.TypeEnv =
    let accessible external =
        external.Visibility = Visibility.Public || List.take (external.Path.Length - 1) external.Path = modulePath
    let relativeTo (path: string list) (prefix: string list) =
        match prefix.Length < path.Length && List.take prefix.Length path = prefix with
        | true -> Some (List.skip prefix.Length path)
        | false -> None
    let visible = externals |> List.filter accessible
    let namesFrom prefix =
        visible |> List.choose (fun external -> relativeTo external.Path prefix |> Option.map (fun name -> name, external.Type))
    let fullPaths = visible |> List.map (fun external -> external.Path, external.Type)
    List.collect namesFrom (opens @ [ modulePath ]) @ fullPaths
    |> List.map (fun (name, externalType) -> SymbolTable.qualifiedKey name, externalType)
    |> Map.ofList

/// The entry point returns i32 and takes `args : unit` (ADR-0011 §5)
let private entryPointSubst (details: FunctionDetails) (location: SourceLocation) (fnType: TypeInference.InferType)
    : Result<TypeInference.Substitution, string> =
    let error message expected actual =
        let e : TypeInference.TypeError =
            { Message = message; Expected = expected; Actual = actual; Location = Some location }
        Error (TypeInference.formatTypeError e)
    match fnType with
    | TypeInference.TFun (paramTypes, returnType) ->
        match returnType, paramTypes with
        | (TypeInference.TVar _ | TypeInference.TCon "i32"), ([] | [ _ ]) ->
            let argsSubst =
                match paramTypes with
                | [ argsType ] -> TypeInference.unify argsType TypeInference.tUnit
                | _ -> Ok TypeInference.emptySubst
            match argsSubst with
            | Result.Error _ ->
                error $"entry point '{details.Identifier}' takes `args : unit`, got {TypeInference.formatType paramTypes.Head}"
                    TypeInference.tUnit paramTypes.Head
            | Ok argsSubst ->
                match TypeInference.unify (TypeInference.applySubst argsSubst returnType) TypeInference.tI32 with
                | Ok returnSubst -> Ok (TypeInference.composeSubst returnSubst argsSubst)
                | Result.Error _ -> Ok argsSubst
        | (TypeInference.TVar _ | TypeInference.TCon "i32"), _ ->
            error $"entry point '{details.Identifier}' takes a single `args` parameter" TypeInference.tUnit TypeInference.tUnit
        | other, _ ->
            error $"entry point '{details.Identifier}' must return i32" TypeInference.tI32 other
    | _ -> Ok TypeInference.emptySubst

/// Run type inference and build type maps.
/// Two-phase: first infer all functions (keeping TVars), then convert to TypeDefinitions.
/// This lets call sites constrain earlier functions' TVars before defaulting to i32.
let inferTypes (ctx: CompileContext) (structs: TypeInference.StructEnv) (externals: TypeInference.TypeEnv) (nodes: ExpressionNode list) : Result<InferResult, string> =
    TypeInference.resetVars ()

    let nestedInfo (nested: TypeInference.NestedFunction) =
        nested.Name,
        { ParamTypes = nested.ParamTypes
          ReturnType = nested.ReturnType
          LocalEnv = nested.LocalEnv
          ParamNames = Set.ofList nested.Parameters
          OuterNames = Set.empty }

    let isEntryPoint (details: FunctionDetails) = ctx.EntryPoint = Some details.Identifier

    // Phase 1: infer all function types, accumulating a global substitution
    let inferFunctions acc (group: ExpressionNode list) =
        match acc with
        | Error _ -> acc
        | Ok (fnInfos, globalSubst, env) ->
            let members = group |> List.choose (fun node -> functionDetailsOf node |> Option.map (fun details -> node, details))
            // apply global substitution to env so call sites see solved types
            let env' = env |> Map.map (fun _ t -> TypeInference.applySubst globalSubst t)
            match TypeInference.inferGroup structs env' (members |> List.map (fun (_, details) -> details.Identifier, details)) |> TypeInference.withLocation group.Head.Location with
            | Result.Error e ->
                Error (TypeInference.formatTypeError e)
            | Ok (inferred, groupSubst) ->
                let nested = TypeInference.takeNestedFunctions () |> List.map nestedInfo
                List.zip members inferred
                |> List.fold (fun acc ((node, details), (fnType, localEnv)) ->
                    match acc with
                    | Error _ -> acc
                    | Ok (fnInfos, subst, env) ->
                        let entrySubst =
                            if isEntryPoint details then entryPointSubst details node.Location (TypeInference.applySubst subst fnType)
                            else Ok TypeInference.emptySubst
                        match entrySubst with
                        | Error e -> Error e
                        | Ok entrySubst ->
                            let subst' = TypeInference.composeSubst entrySubst subst
                            let fnType = TypeInference.applySubst subst' fnType
                            let localEnv = localEnv |> Map.map (fun _ t -> TypeInference.applySubst subst' t)
                            match fnType with
                            | TypeInference.TFun (paramTypes, returnType) ->
                                let info = {
                                    ParamTypes = paramTypes
                                    ReturnType = returnType
                                    LocalEnv = localEnv
                                    ParamNames = details.Parameters |> List.map (fun p -> let (Word w) = p.Name in w) |> Set.ofList
                                    OuterNames = env' |> Map.toSeq |> Seq.map fst |> Set.ofSeq
                                }
                                Ok ((details.Identifier, info) :: fnInfos, subst', Map.add details.Identifier fnType env)
                            | _ -> Ok (fnInfos, subst', Map.add details.Identifier fnType env)
                ) (Ok ((List.rev nested) @ fnInfos, TypeInference.composeSubst groupSubst globalSubst, env))

    let inferNode acc (node: ExpressionNode) =
            match acc with
            | Error _ -> acc
            | Ok (fnInfos, globalSubst, env) ->
                match node.Expr with
                | LetBindingExpression letBinding ->
                    let env' = env |> Map.map (fun _ t -> TypeInference.applySubst globalSubst t)
                    match TypeInference.infer structs env' node with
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
                    | Result.Error e -> Error (TypeInference.formatTypeError e)
                | ExternDeclaration details ->
                    let env' =
                        writtenSignature (details.Parameters |> List.map _.Type) details.ReturnType
                        |> Option.fold (fun known signature -> Map.add details.Identifier signature known) env
                    Ok (fnInfos, globalSubst, env')
                | _ -> Ok (fnInfos, globalSubst, env)

    let deferredChecks = ResizeArray<TypeInference.DeferredConstraint>()
    let phase1 =
        nodes
        |> groupRecursive functionDetailsOf
        |> List.fold (fun acc group ->
            let result =
                match group with
                | [ node ] when (functionDetailsOf node).IsNone -> inferNode acc node
                | _ -> inferFunctions acc group
            deferredChecks.AddRange(TypeInference.takeDeferred ())
            result
        ) (Ok ([], TypeInference.emptySubst, externals))

    let boundLets = TypeInference.takeLetTypes ()
    let letTypes (globalSubst: TypeInference.Substitution) =
        boundLets |> List.fold (fun acc (location, inferType) ->
            match acc with
            | Error _ -> acc
            | Ok types ->
                TypeInference.applySubst globalSubst inferType
                |> convertType "let binding"
                |> Result.map (fun typeDef -> Map.add location typeDef types)
        ) (Ok Map.empty)

    let genericCalls = TypeInference.takeGenericCalls ()
    let callTypeArgs (globalSubst: TypeInference.Substitution) =
        genericCalls |> List.fold (fun acc (location, signature, typeArgs) ->
            match acc with
            | Error _ -> acc
            | Ok known ->
                let converted =
                    typeArgs
                    |> List.map (TypeInference.applySubst globalSubst)
                    |> List.map2 (TypeInference.toTypeArgument signature) signature.TypeParams
                    |> List.fold (fun acc typeArg ->
                        match acc, typeArg with
                        | Ok args, Ok arg -> Ok (args @ [ arg ])
                        | Error e, _ | _, Error e -> Error e) (Ok [])
                match converted with
                | Ok args -> Ok (Map.add location args known)
                | Error message -> Error $"type error: {message} at {formatLocation location}"
        ) (Ok Map.empty)

    let deferredError (globalSubst: TypeInference.Substitution) =
        deferredChecks
        |> Seq.tryPick (fun deferred ->
            match TypeInference.checkDeferred globalSubst deferred with
            | Ok () -> None
            | Error e -> Some (TypeInference.formatTypeError e))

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
        ) (callTypeArgs globalSubst
           |> Result.bind (fun calls ->
               letTypes globalSubst
               |> Result.map (fun lets -> { TypeMap = Map.empty; BodyTypes = Map.empty; LetTypes = lets; CallTypeArgs = calls })))

/// Set each let binding's type and each generic call's type arguments
let rec private applyBodyTypes (result: InferResult) (node: ExpressionNode) : ExpressionNode =
    let expr =
        match mapChildren (applyBodyTypes result) node.Expr with
        | LetBindingExpression lb ->
            LetBindingExpression { lb with Type = Map.tryFind node.Location result.LetTypes |> Option.defaultValue lb.Type }
        | FunctionCallExpression call ->
            FunctionCallExpression { call with TypeArgs = Map.tryFind node.Location result.CallTypeArgs |> Option.defaultValue [] }
        | other -> other
    { node with Expr = expr }

/// Apply inferred types to a list of lowered definitions.
/// Replaces Inferred parameter and return types with concrete types from the type map.
/// Also updates let binding types in function bodies.
let private applyInferredTypes (result: InferResult) (defs: TopLevelDef list) : TopLevelDef list =
    defs |> List.map (fun def ->
        match def with
        | TopFunction functionDef ->
            match Map.tryFind functionDef.Name result.TypeMap with
            | Some (paramTypes, returnType) ->
                let bodyTypes = Map.tryFind functionDef.Name result.BodyTypes |> Option.defaultValue Map.empty
                // lambda-lifted functions take their captured variables first
                let capturedCount = functionDef.Parameters.Length - paramTypes.Length
                let updatedParams =
                    if capturedCount < 0 then functionDef.Parameters
                    else
                        functionDef.Parameters
                        |> List.mapi (fun index param ->
                            if index < capturedCount then
                                { param with Type = Map.tryFind param.Name bodyTypes |> Option.defaultValue param.Type }
                            else { param with Type = paramTypes[index - capturedCount] })
                let updatedBody = functionDef.Body |> List.map (applyBodyTypes result)
                TopFunction { functionDef with ReturnType = returnType; Parameters = updatedParams; Body = updatedBody }
            | None -> def
        | TopExtern _ | TopStruct _ -> def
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

/// ADR-0012.2p: a top-level value runs again on every use, so it can't call anything
let private checkConstantValues (nodes: ExpressionNode list) : Result<unit, string> =
    let rec firstCall (node: ExpressionNode) =
        match node.Expr with
        | FunctionCallExpression _ -> Some node.Location
        | expr -> children expr |> List.tryPick firstCall
    let offender =
        nodes
        |> List.tryPick (fun node ->
            match node.Expr with
            | LetBindingExpression binding -> firstCall binding.Value |> Option.map (fun location -> binding.Name, location)
            | _ -> None)
    match offender with
    | Some (name, location) ->
        Error $"top-level value '{name}' must be a constant, but calls a function at {formatLocation location}; make it a function: `let {name} () = ...`"
    | None -> Ok ()

let private needsUnsafe (what: string) (location: SourceLocation) =
    $"{what} at {formatLocation location} needs a project with `unsafe: true` in its furst.yaml"

let private isUnsafePath (path: string list) =
    List.truncate Intrinsics.unsafeModule.Length path = Intrinsics.unsafeModule

/// ADR-0011.1p: declarations that need `unsafe: true`
let checkUnsafeAllowed (allowUnsafe: bool) (nodes: ExpressionNode list) : Result<unit, string> =
    let rec firstUnsafe (node: ExpressionNode) =
        match node.Expr with
        | ExternDeclaration details -> Some (needsUnsafe $"`extern` '{details.Identifier}'" node.Location)
        | OpenDeclaration path when isUnsafePath path -> Some (needsUnsafe $"`open {SymbolTable.qualifiedKey path}`" node.Location)
        | ModuleDeclaration (_, body) -> body |> List.tryPick firstUnsafe
        | _ -> None
    match allowUnsafe, nodes |> List.tryPick firstUnsafe with
    | false, Some message -> Error message
    | _ -> Ok ()

/// Modules may each declare the same C function, as long as they agree on its types
let checkExternSignatures (defs: TopLevelDef list) : Result<unit, string> =
    let signature (ext: LoweredExternDef) = ext.Parameters |> List.map _.Type, ext.ReturnType
    let fullName (ext: LoweredExternDef) =
        let (ModulePath parts) = ext.ModulePath
        SymbolTable.qualifiedKey (parts @ [ ext.Name ])
    let conflict =
        defs
        |> List.choose (function TopExtern ext -> Some ext | _ -> None)
        |> List.groupBy _.Symbol
        |> List.tryPick (fun (symbol, declarations) ->
            match declarations |> List.distinctBy signature with
            | first :: second :: _ -> Some (symbol, first, second)
            | _ -> None)
    match conflict with
    | Some (symbol, first, second) ->
        Error $"'{fullName first}' and '{fullName second}' declare the C function `{symbol}` with different types"
    | None -> Ok ()

/// Full lowering pipeline: Resolve structs -> Check -> Lower -> Apply types.
let lowerWith (known: Known) (ctx: CompileContext) (nodes: ExpressionNode list) : Result<TopLevelDef list, string> =
    let knownStructs = known.Structs |> List.rev |> List.map toStructDecl
    let opens = Intrinsics.coreModule :: known.Opens @ (nodes |> List.choose (fun node -> match node.Expr with OpenDeclaration parts -> Some parts | _ -> None))
    let externals = visibleExternals ctx.ModulePath opens known.Functions
    let knownValues =
        externals
        |> Map.filter (fun _ externalType -> match externalType with TypeInference.TFun _ | TypeInference.TGeneric _ -> false | _ -> true)
        |> Map.keys
        |> Set.ofSeq
    match checkConstantValues nodes |> Result.bind (fun () -> StructResolver.resolveNodes knownStructs knownValues ctx.ModulePath nodes) with
    | Error e -> Error e
    | Ok (nodes, structs) ->
        match inferTypes ctx (structs |> List.map toStructInfo) externals nodes with
        | Error e -> Error e
        | Ok result ->
            nodes
            |> LambdaLifting.liftLambdas ctx.ModulePath opens
            |> applyInferredTypes result
            |> Ok

let lower (ctx: CompileContext) (nodes: ExpressionNode list) : Result<TopLevelDef list, string> =
    lowerWith noneKnown ctx nodes

/// Collect all let-bound names from a function body
let private collectLetBindings (body: ExpressionNode list) : Set<string> =
    body |> List.choose (fun node ->
        match node.Expr with
        | LetBindingExpression lb -> Some lb.Name
        | _ -> None)
    |> Set.ofList

/// Referenced identifiers and function names in an expression tree, with where they're used
let rec private collectRefs (node: ExpressionNode) : (string * SourceLocation) list =
    match node.Expr with
    | IdentifierExpression name -> [ name, node.Location ]
    | FunctionCallExpression call -> (call.FunctionName, node.Location) :: List.collect collectRefs call.Arguments
    | IfExpression ifExpr ->
        let branchRefs (body: ExpressionNode list) =
            let locals = collectLetBindings body
            body |> List.collect collectRefs |> List.filter (fun (name, _) -> not (Set.contains name locals))
        collectRefs ifExpr.Condition @ branchRefs ifExpr.Then @ branchRefs ifExpr.Else
    | expr -> children expr |> List.collect collectRefs

/// The table as seen from inside a function: its own module first, then its opens, last one first
let private scopeOf (table: SymbolTable.SymbolTable) (fn: LoweredFunctionDef) : SymbolTable.SymbolTable =
    let (ModulePath parts) = fn.ModulePath
    fn.Opens @ [ parts ] |> List.fold (fun scope opened -> SymbolTable.addOpen opened scope) table

/// Check for forward references: each def's body can only reference symbols declared before it.
/// Accepts an initial symbol table (e.g. pre-seeded with dependency symbols).
/// Returns Error with location info on first forward reference found.
let checkForwardReferences (initialTable: SymbolTable.SymbolTable) (defs: TopLevelDef list) : Result<SymbolTable.SymbolTable, string> =
    defs |> List.fold (fun state def ->
        match state with
        | Result.Error _ -> state
        | Ok table ->
            match def with
            | TopFunction fn ->
                let paramNames = fn.Parameters |> List.map (fun p -> p.Name) |> Set.ofList
                let locals = Set.unionMany [ paramNames; collectLetBindings fn.Body; Set.ofList fn.RecursiveGroup ]
                let (ModulePath parts) = fn.ModulePath
                let scope = scopeOf table fn
                let resolves name = SymbolTable.resolveSymbolFrom parts name scope |> Option.isSome
                let isBuiltin name = name = IgnoreFunction && not (resolves name)
                let forwardRef =
                    fn.Body
                    |> List.collect collectRefs
                    |> List.tryFind (fun (name, _) -> not (Set.contains name locals || isBuiltin name || resolves name))
                match forwardRef with
                | Some (name, location) ->
                    let ownName = fn.Name.Split('$') |> Array.last
                    match name = ownName with
                    | true ->
                        Result.Error $"undeclared symbol '{name}' in '{fn.Name}' at {formatLocation location}: a function can only refer to itself when defined with 'let rec'"
                    | false ->
                        Result.Error $"forward reference to undeclared symbol '{name}' in '{fn.Name}' at {formatLocation location}"
                | None ->
                    let fullPath = parts @ [fn.Name]
                    SymbolTable.addSymbol fullPath fn.Visibility fn.Parameters.Length table
            | TopExtern ext ->
                let (ModulePath parts) = ext.ModulePath
                SymbolTable.addSymbol (parts @ [ ext.Name ]) ext.Visibility ext.Parameters.Length table
            | TopStruct structDef ->
                let (ModulePath parts) = structDef.ModulePath
                let fullPath = parts @ [structDef.Name]
                SymbolTable.addSymbol fullPath Visibility.Public 0 table
    ) (Ok initialTable)

/// Replace every name in function bodies with the full path it refers to; parameters and `let`s stay as they are
let resolveNames (symTable: SymbolTable.SymbolTable) (defs: TopLevelDef list) : TopLevelDef list =
    let resolveFunction (fn: LoweredFunctionDef) =
        let (ModulePath parts) = fn.ModulePath
        let scope = scopeOf symTable fn
        let resolveName (locals: Set<string>) name =
            match Set.contains name locals, SymbolTable.resolveSymbolFrom parts name scope with
            | false, Some info -> SymbolTable.qualifiedKey info.FullPath
            | _ -> name
        let rec resolve (locals: Set<string>) (node: ExpressionNode) : ExpressionNode =
            let expr =
                match node.Expr with
                | FunctionCallExpression call ->
                    FunctionCallExpression {
                        call with
                            FunctionName = resolveName locals call.FunctionName
                            Arguments = List.map (resolve locals) call.Arguments }
                | IdentifierExpression name -> IdentifierExpression (resolveName locals name)
                | IfExpression ifExpr ->
                    IfExpression {
                        Condition = resolve locals ifExpr.Condition
                        Then = resolveBody locals ifExpr.Then
                        Else = resolveBody locals ifExpr.Else }
                | other -> mapChildren (resolve locals) other
            { node with Expr = expr }
        and resolveBody (locals: Set<string>) (body: ExpressionNode list) : ExpressionNode list =
            body
            |> List.mapFold (fun locals node ->
                match node.Expr with
                | LetBindingExpression binding -> resolve locals node, Set.add binding.Name locals
                | _ -> resolve locals node, locals) locals
            |> fst
        { fn with Body = resolveBody (fn.Parameters |> List.map _.Name |> Set.ofList) fn.Body }

    defs |> List.map (function
        | TopFunction fn -> TopFunction (resolveFunction fn)
        | other -> other)

/// Names are full paths by now, so this also catches `Furst.Unsafe` used without an `open` (ADR-0011.1p)
let checkUnsafeNames (allowUnsafe: bool) (defs: TopLevelDef list) : Result<unit, string> =
    let firstUnsafe =
        defs
        |> List.collect (function TopFunction fn -> fn.Body |> List.collect collectRefs | _ -> [])
        |> List.tryFind (fun (name, _) -> name.Split('.') |> Array.toList |> isUnsafePath)
    match allowUnsafe, firstUnsafe with
    | false, Some (name, location) -> Error (needsUnsafe $"`{name}`" location)
    | _ -> Ok ()

/// Dependency manifests don't carry struct fields, so a struct from one can't be read, written or measured
let checkPointeeLayouts (defs: TopLevelDef list) : Result<unit, string> =
    let structs =
        defs
        |> List.choose (function TopStruct s -> Some (toStructDecl s).FullName | _ -> None)
        |> Set.ofList
    let rec structHeld typeDef =
        match typeDef with
        | UserDefined name -> Some name
        | FixedArray (element, _) -> structHeld element
        | _ -> None
    let rec firstUnknown (node: ExpressionNode) =
        let own =
            match node.Expr with
            | FunctionCallExpression { FunctionName = name; TypeArgs = pointee :: _ } ->
                Intrinsics.tryPointerOperation name
                |> Option.filter Intrinsics.needsLayout
                |> Option.bind (fun _ -> structHeld pointee)
                |> Option.filter (fun held -> not (Set.contains held structs))
                |> Option.map (fun held -> name, held, node.Location)
            | _ -> None
        own |> Option.orElseWith (fun () -> children node.Expr |> List.tryPick firstUnknown)
    match defs |> List.tryPick (function TopFunction fn -> fn.Body |> List.tryPick firstUnknown | _ -> None) with
    | Some (name, pointee, location) ->
        Error $"`{name}` at {formatLocation location} needs the fields of '{pointee}', which belongs to a dependency"
    | None -> Ok ()

let rec private unshadowNode (shadowed: Set<string>) (node: ExpressionNode) : ExpressionNode =
    let recurse = unshadowNode shadowed
    let expr =
        match node.Expr with
        | ConversionExpression (target, arg) when Set.contains (typeName target) shadowed ->
            FunctionCallExpression { FunctionName = typeName target; TypeArgs = []; Arguments = [ recurse arg ] }
        | other -> mapChildren recurse other
    { node with Expr = expr }

/// A user definition named like a primitive type (e.g. `let double x = ...`) shadows the
/// built-in conversion, as in F#. Turns the parser's conversion back into a call for those names.
let unshadowConversions (shadowed: Set<string>) (nodes: ExpressionNode list) : ExpressionNode list =
    match shadowed.IsEmpty with
    | true -> nodes
    | false -> nodes |> List.map (unshadowNode shadowed)
