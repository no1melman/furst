module Compiler

open System
open System.IO
open System.Collections.Concurrent
open System.Threading.Tasks
open Types
open Ast
open TokenCombinators

let readFile (path: string) =
    if File.Exists path then
        Ok (File.ReadAllText path)
    else
        Result.Error $"File not found: {path}"

let formatError (source: string) (error: CompileError) =
    let (Line line) = error.Line
    let (Column col) = error.Column
    let (TokenLength len) = error.Length
    let lines = source.Split('\n')
    let lineIdx = int line - 1
    eprintfn "Error: %s" error.Message
    eprintfn "  at line %d, column %d" line col
    if lineIdx >= 0 && lineIdx < lines.Length then
        let srcLine = lines.[lineIdx]
        eprintfn "  | %s" srcLine
        let carets = System.String(' ', int col) + System.String('^', max 1 len)
        eprintfn "  | %s" carets

let deriveModulePath (libRoot: string option) (filePath: string) : ModulePath =
    let normalized = filePath.Replace('\\', '/')
    let stripped =
        match normalized.IndexOf("src/") with
        | i when i >= 0 -> normalized.Substring(i + 4)
        | _ -> normalized
    let noExt = Path.GetFileNameWithoutExtension(stripped) |> fun name ->
        let dir = Path.GetDirectoryName(stripped)
        if String.IsNullOrEmpty(dir) then name
        else dir.Replace('\\', '/') + "/" + name
    let fileParts =
        noExt.Split('/')
        |> Array.filter (fun s -> s <> "")
        |> Array.map (fun s -> string (Char.ToUpper s.[0]) + s.[1..])
        |> Array.toList
    let allParts =
        match libRoot with
        | Some root ->
            let libParts = root.Split('.') |> Array.toList
            libParts @ fileParts
        | None -> fileParts
    ModulePath allParts

let parseFile (filePath: string) : Result<ExpressionNode list * string, string> =
    match readFile filePath with
    | Result.Error error -> Result.Error error
    | Ok source ->
        match Lexer.tokenise filePath source with
        | Result.Error error -> Result.Error $"Parse error in {filePath}: {error}"
        | Ok rows ->
            match RowParser.parseFile rows emptyState with
            | Result.Error error ->
                formatError source error
                Result.Error $"AST error in {filePath}: {error.Message}"
            | Ok (nodes, _state) ->
                Ok (nodes, source)

let knownAfter (known: Pipeline.Known) (lowered: Lowered.TopLevelDef list) : Pipeline.Known =
    { known with
        Structs = known.Structs @ (lowered |> List.choose (function Lowered.TopStruct s -> Some s | _ -> None))
        Functions = known.Functions @ (lowered |> List.choose Pipeline.externalOf) }

/// Lower one file's nodes; `known` holds what earlier files and dependencies declared
let lowerFileNodes (known: Pipeline.Known) (ctx: CompileContext) (nodes: ExpressionNode list) : Result<Lowered.TopLevelDef list, string> =
    let mutable currentCtx = ctx
    let mutable currentGroup : ExpressionNode list = []
    let mutable allLowered : Lowered.TopLevelDef list = []
    let mutable fileOpens : string list list = []
    let mutable error : string option = None
    let knownNow () = { knownAfter known allLowered with Opens = known.Opens @ fileOpens }

    for node in nodes do
        if error.IsNone then
            match node.Expr with
            | LibDeclaration parts ->
                if not currentGroup.IsEmpty then
                    match Pipeline.lowerWith (knownNow ()) currentCtx (List.rev currentGroup) with
                    | Ok lowered -> allLowered <- allLowered @ lowered
                    | Error e -> error <- Some e
                    currentGroup <- []
                let (ModulePath currentParts) = ctx.ModulePath
                let modPart = currentParts |> List.tryLast |> Option.toList
                currentCtx <- { currentCtx with ModulePath = ModulePath (parts @ modPart) }
            | ModuleDeclaration (parts, []) ->
                if not currentGroup.IsEmpty then
                    match Pipeline.lowerWith (knownNow ()) currentCtx (List.rev currentGroup) with
                    | Ok lowered -> allLowered <- allLowered @ lowered
                    | Error e -> error <- Some e
                    currentGroup <- []
                currentCtx <- { currentCtx with ModulePath = ModulePath parts }
            | ModuleDeclaration (parts, body) ->
                if not currentGroup.IsEmpty then
                    match Pipeline.lowerWith (knownNow ()) currentCtx (List.rev currentGroup) with
                    | Ok lowered -> allLowered <- allLowered @ lowered
                    | Error e -> error <- Some e
                    currentGroup <- []
                if error.IsNone then
                    match Pipeline.lowerWith (knownNow ()) { currentCtx with ModulePath = ModulePath parts } body with
                    | Ok lowered -> allLowered <- allLowered @ lowered
                    | Error e -> error <- Some e
            | OpenDeclaration parts ->
                fileOpens <- fileOpens @ [ parts ]
                currentGroup <- node :: currentGroup
            | _ ->
                currentGroup <- node :: currentGroup

    if error.IsNone && not currentGroup.IsEmpty then
        match Pipeline.lowerWith (knownNow ()) currentCtx (List.rev currentGroup) with
        | Ok lowered -> allLowered <- allLowered @ lowered
        | Error e -> error <- Some e

    match error with
    | Some e -> Result.Error e
    | None -> Ok allLowered

/// Load a .fsi manifest and register its symbols in the given table.
/// Format: "qualified.path paramCount" per line.
let loadManifest (path: string) (table: SymbolTable.SymbolTable) : Result<SymbolTable.SymbolTable, string> =
    if not (File.Exists path) then
        Result.Error $"manifest not found: {path}"
    else
        let lines = File.ReadAllLines(path)
        lines |> Array.fold (fun tableResult line ->
            match tableResult with
            | Result.Error _ -> tableResult
            | Ok tbl ->
                let parts = line.Split(' ')
                if parts.Length < 2 then Ok tbl
                else
                    let qualifiedName = parts.[0]
                    let paramCount = int parts.[1]
                    let symbolPath = qualifiedName.Split('.') |> Array.toList
                    SymbolTable.addSymbol symbolPath Visibility.Public paramCount tbl
        ) (Ok table)

/// Typed signatures from a .fsi manifest: "qualified.path paramCount returnType paramTypes..."
let manifestExternals (path: string) : Pipeline.External list =
    let (|AppliedTo|_|) (head: string) (name: string) =
        let prefix = $"{head}<"
        match name.StartsWith prefix && name.EndsWith '>' with
        | true -> Some name[prefix.Length .. name.Length - 2]
        | false -> None
    let (|ArrayOf|_|) (name: string) =
        match name.EndsWith ']', name.LastIndexOf '[' with
        | true, start when start > 0 -> Some (name[.. start - 1], int64 name[start + 1 .. name.Length - 2])
        | _ -> None
    let rec manifestType (name: string) =
        match name with
        | ArrayOf (element, size) -> arrayOf (manifestType element) size
        | AppliedTo RawPtrType pointee -> rawPtrTo (manifestType pointee)
        | AppliedTo SliceType element -> sliceOf (manifestType element)
        | _ -> tryPrimitiveType name |> Option.defaultValue (UserDefined name)
    let inferType name = manifestType name |> TypeInference.fromTypeDefinition
    match File.Exists path with
    | false -> []
    | true ->
        File.ReadAllLines(path)
        |> Array.toList
        |> List.choose (fun line ->
            match line.Split(' ', StringSplitOptions.RemoveEmptyEntries) |> Array.toList with
            | qualifiedName :: paramCount :: returnType :: paramTypes when paramTypes.Length = int paramCount ->
                match inferType returnType, paramTypes |> List.map inferType with
                | Some returnType, paramTypes when paramTypes |> List.forall Option.isSome ->
                    Some { Pipeline.External.Path = qualifiedName.Split('.') |> Array.toList
                           Pipeline.External.Visibility = Visibility.Public
                           Pipeline.External.Type = Pipeline.signatureType (List.choose id paramTypes) returnType }
                | _ -> None
            | _ -> None)

/// What each function in the given manifests takes and returns, by full name
let private dependencySignatures (manifests: string list) : Locality.Signatures =
    let signatureOf (external: Pipeline.External) =
        let parameters, returnType =
            match external.Type with
            | TypeInference.TFun (parameters, returnType) -> parameters, returnType
            | value -> [], value
        match returnType :: parameters |> List.choose (TypeInference.toTypeDefinition >> Result.toOption) with
        | returnType :: types when types.Length = parameters.Length -> Some (types, returnType)
        | _ -> None
    manifests
    |> List.collect manifestExternals
    |> List.choose (fun external ->
        signatureOf external |> Option.map (fun signature -> SymbolTable.qualifiedKey external.Path, signature))
    |> Map.ofList

/// What each function in the given manifests returns, by full name
let dependencyTypes (manifests: string list) : Map<string, TypeDefinitions> =
    dependencySignatures manifests |> Map.map (fun _ (_, returnType) -> returnType)

/// Top-level names a file declares, paired with the module each lands in
let private declaredNames (ModulePath defaultParts) (nodes: ExpressionNode list) : (string list * string) list =
    let nameOf expr =
        match expr with
        | FunctionDefinitionExpression (FunctionDefinition details) -> Some details.Identifier
        | LetBindingExpression binding -> Some binding.Name
        | ExternDeclaration details -> Some details.Identifier
        | _ -> None
    nodes
    |> List.fold (fun (current, acc) node ->
        match node.Expr with
        | ModuleDeclaration (parts, []) -> parts, acc
        | ModuleDeclaration (parts, body) -> current, (body |> List.choose (fun bodyNode -> nameOf bodyNode.Expr) |> List.map (fun name -> parts, name)) @ acc
        | expr -> current, (nameOf expr |> Option.map (fun name -> current, name) |> Option.toList) @ acc
    ) (defaultParts, [])
    |> snd

let private openedModules (nodes: ExpressionNode list) : string list list =
    nodes |> List.collect (fun node ->
        match node.Expr with
        | OpenDeclaration parts -> [ parts ]
        | ModuleDeclaration (_, body) -> body |> List.choose (fun bodyNode -> match bodyNode.Expr with OpenDeclaration parts -> Some parts | _ -> None)
        | _ -> [])

/// Conversion names shadowed by a definition in the file itself or in a module it opens
let private shadowedConversions (allDeclared: (string list * string) list) (own: (string list * string) list) (opens: string list list) =
    let endsWith (suffix: string list) (path: string list) =
        path.Length >= suffix.Length && List.skip (path.Length - suffix.Length) path = suffix
    let opened = allDeclared |> List.filter (fun (modulePath, _) -> opens |> List.exists (fun o -> endsWith o modulePath))
    own @ opened
    |> List.map snd
    |> List.filter (fun name -> (tryPrimitiveType name).IsSome)
    |> Set.ofList

type CompileOptions = {
    LibRoot: string option
    Manifests: string list
    AllowUnsafe: bool
}

let defaultOptions = { LibRoot = None; Manifests = []; AllowUnsafe = false }

let compileFiles (options: CompileOptions) (files: string list) : Result<Lowered.TopLevelDef list, string> =
    let { LibRoot = libRoot; Manifests = manifests } = options
    let indexMap = files |> List.mapi (fun i f -> (f, i)) |> Map.ofList
    let projectType = if libRoot.IsNone then Executable else Library
    let entryPoint = if libRoot.IsNone then Some Pipeline.EntryPointName else None
    let results = ConcurrentDictionary<int, Lowered.TopLevelDef list>()
    let errors = ConcurrentBag<string>()

    let parsed = ConcurrentDictionary<int, ExpressionNode list * ModulePath>()
    Parallel.ForEach(files, fun file ->
        match parseFile file with
        | Result.Error error -> errors.Add(error)
        | Ok (nodes, _source) ->
            match Pipeline.checkUnsafeAllowed options.AllowUnsafe nodes with
            | Result.Error error -> errors.Add $"Error in {file}: {error}"
            | Ok () -> parsed.[indexMap.[file]] <- (nodes, deriveModulePath libRoot file)
    ) |> ignore

    let declared =
        parsed |> Seq.map (fun entry -> entry.Key, declaredNames (snd entry.Value) (fst entry.Value)) |> Map.ofSeq
    let allDeclared = declared |> Map.toList |> List.collect snd

    // files lower in order: a file sees the signatures and structs of the files before it
    if errors.IsEmpty then
        let dependencies = { Pipeline.noneKnown with Functions = Pipeline.intrinsics @ (manifests |> List.collect manifestExternals) }
        files |> List.fold (fun (known: Pipeline.Known) file ->
            match errors.IsEmpty with
            | false -> known
            | true ->
                let index = indexMap.[file]
                let nodes, modulePath = parsed.[index]
                let shadowed = shadowedConversions allDeclared declared.[index] (openedModules nodes)
                let ctx = { ProjectType = projectType; EntryPoint = entryPoint; ModulePath = modulePath }
                match lowerFileNodes known ctx (Pipeline.unshadowConversions shadowed nodes) with
                | Ok lowered ->
                    results.[index] <- lowered
                    knownAfter known lowered
                | Error error ->
                    errors.Add($"Type error in {file}: {error}")
                    known
        ) dependencies |> ignore

    if not (errors.IsEmpty) then
        Result.Error (errors |> Seq.head)
    else
        let ordered =
            [0 .. files.Length - 1]
            |> List.collect (fun i -> results.[i])
        let builtins =
            Pipeline.intrinsics |> List.fold (fun table intrinsic ->
                table |> Result.bind (SymbolTable.addSymbol intrinsic.Path intrinsic.Visibility 1)) (Ok SymbolTable.empty)
        // seed symbol table with dependency symbols from manifests
        let seedResult =
            manifests |> List.fold (fun acc path ->
                match acc with
                | Result.Error _ -> acc
                | Ok tbl -> loadManifest path tbl
            ) builtins
        match seedResult with
        | Result.Error error -> Result.Error error
        | Ok seedTable ->
            match Pipeline.checkExternSignatures ordered |> Result.bind (fun () -> Pipeline.checkForwardReferences seedTable ordered) with
            | Result.Error error -> Result.Error error
            | Ok symTable ->
                // the backend emits an executable's entry point under its bare name
                let pathOf (fn: Lowered.LoweredFunctionDef) = let (ModulePath parts) = fn.ModulePath in parts @ [ fn.Name ]
                let isEntryPoint (fn: Lowered.LoweredFunctionDef) = entryPoint = Some fn.Name
                let symTable =
                    ordered |> List.fold (fun table def ->
                        match def with
                        | Lowered.TopFunction fn when isEntryPoint fn -> SymbolTable.redirect (pathOf fn) [ fn.Name ] table
                        | _ -> table) symTable
                let resolved = Pipeline.resolveNames symTable ordered
                Pipeline.checkUnsafeNames options.AllowUnsafe resolved
                |> Result.bind (fun () -> Pipeline.checkPointeeLayouts resolved)
                |> Result.map (fun () ->
                    resolved |> List.map (function
                        | Lowered.TopFunction fn when isEntryPoint fn -> Lowered.TopFunction { fn with ModulePath = ModulePath [] }
                        | def -> def))
                |> Result.bind (fun defs -> Locality.check (dependencySignatures manifests) defs |> Result.map (fun () -> defs))
