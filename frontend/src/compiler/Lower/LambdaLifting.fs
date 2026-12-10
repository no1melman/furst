module LambdaLifting

open Types
open Ast
open Lowered

let private loweredParams (parameters: ParameterExpression list) : LoweredParam list =
    parameters |> List.map (fun param -> let (Word word) = param.Name in { Name = word; Type = param.Type })

let private bodyOf (details: FunctionDetails) =
    let (BodyExpression body) = details.Body
    body

let rec private collectIdents (nodes: ExpressionNode list) : Set<string> =
    nodes |> List.fold (fun acc node ->
        match node.Expr with
        | IdentifierExpression name -> Set.add name acc
        | FunctionCallExpression functionCall ->
            Set.add functionCall.FunctionName acc |> Set.union (collectIdents functionCall.Arguments)
        | expr -> collectIdents (children expr) |> Set.union acc
    ) Set.empty

/// Definitions keep their source order: a lifted function goes right before the function it was written in,
/// so everything a definition uses is either above it or in its `RecursiveGroup`
let liftLambdas (modulePath: ModulePath) (opens: string list list) (nodes: ExpressionNode list) : TopLevelDef list =
    let mutable hoisted : LoweredFunctionDef list = []
    // nested function name -> mangled name, for the scope being lifted
    let mutable nameRewrites : Map<string, string> = Map.empty
    // mangled name -> enclosing variables it captures, passed before its own arguments
    let mutable captures : Map<string, LoweredParam list> = Map.empty
    // the `let rec` groups around the function being lifted
    let mutable enclosingGroups : string list = []

    let scoped (lift: unit -> 'a) : 'a =
        let savedRewrites, savedGroups = nameRewrites, enclosingGroups
        let result = lift ()
        nameRewrites <- savedRewrites
        enclosingGroups <- savedGroups
        result

    let liftedIn (recursiveGroup: string list) (lift: unit -> 'a) : 'a =
        scoped (fun () ->
            enclosingGroups <- recursiveGroup
            lift ())

    let rec liftBody (parentName: string) (scope: LoweredParam list) (body: ExpressionNode list) : ExpressionNode list =
        match body with
        | [] -> []
        | { Expr = FunctionDefinitionExpression _ } :: _ ->
            let group, rest = takeRecursiveGroup functionDetailsOf body
            liftGroup parentName scope group |> ignore
            liftBody parentName scope rest
        | ({ Expr = LetBindingExpression letBinding } as node) :: rest ->
            let bound = { Name = letBinding.Name; Type = letBinding.Type }
            let scope' = (scope |> List.filter (fun param -> param.Name <> letBinding.Name)) @ [ bound ]
            liftNode parentName scope node :: liftBody parentName scope' rest
        | node :: rest -> liftNode parentName scope node :: liftBody parentName scope rest

    /// Hoist a nested function, or a `let rec ... and ...` group. Group members share one set of
    /// captured variables so that calls between them can pass it along.
    and liftGroup (parentName: string) (scope: LoweredParam list) (group: ExpressionNode list) : ExpressionNode list =
        let members = group |> List.choose (fun node -> functionDetailsOf node |> Option.map (fun details -> node, details))
        let mangled (details: FunctionDetails) = parentName + "$" + details.Identifier
        let recursive = members |> List.exists (fun (_, details) -> details.Recursion <> NonRecursive)
        let registerNames () =
            for _, details in members do
                nameRewrites <- Map.add details.Identifier (mangled details) nameRewrites
        if recursive then registerNames ()

        let idents = members |> List.map (snd >> bodyOf >> collectIdents) |> Set.unionMany
        let capturedByCallees =
            idents
            |> Seq.choose (fun name -> Map.tryFind name nameRewrites |> Option.bind (fun m -> Map.tryFind m captures))
            |> Seq.collect (List.map _.Name)
            |> Set.ofSeq
        let captured =
            scope |> List.filter (fun param -> Set.contains param.Name idents || Set.contains param.Name capturedByCallees)
        for _, details in members do
            captures <- Map.add (mangled details) captured captures

        let recursiveGroup = (if recursive then members |> List.map (snd >> mangled) else []) @ enclosingGroups
        for node, details in members do
            let allParams = captured @ loweredParams details.Parameters
            let liftedBody = liftedIn recursiveGroup (fun () -> liftBody (mangled details) allParams (bodyOf details))
            hoisted <- {
                Name = mangled details
                ReturnType = details.Type
                Parameters = allParams
                Body = liftedBody
                Location = node.Location
                ModulePath = modulePath
                Visibility = Visibility.Private
                RecursiveGroup = recursiveGroup
                Opens = opens
            } :: hoisted

        if not recursive then registerNames ()
        members |> List.map (fun (node, details) -> nodeAt node.Location (IdentifierExpression (mangled details)))

    and liftNode (parentName: string) (scope: LoweredParam list) (node: ExpressionNode) : ExpressionNode =
        let lift = liftNode parentName scope
        match node.Expr with
        | FunctionDefinitionExpression _ -> liftGroup parentName scope [ node ] |> List.head
        | FunctionCallExpression functionCall ->
            let rewrittenName = Map.tryFind functionCall.FunctionName nameRewrites |> Option.defaultValue functionCall.FunctionName
            let extraArgs =
                Map.tryFind rewrittenName captures
                |> Option.defaultValue []
                |> List.map (fun param -> nodeAt node.Location (IdentifierExpression param.Name))
            { node with Expr = FunctionCallExpression { functionCall with FunctionName = rewrittenName; Arguments = extraArgs @ List.map lift functionCall.Arguments } }
        | IfExpression ifExpr ->
            { node with
                Expr = IfExpression {
                    Condition = lift ifExpr.Condition
                    Then = scoped (fun () -> liftBody parentName scope ifExpr.Then)
                    Else = scoped (fun () -> liftBody parentName scope ifExpr.Else) } }
        | other -> { node with Expr = mapChildren lift other }

    let lowerNode (recursiveGroup: string list) (node: ExpressionNode) : TopLevelDef list =
        match node.Expr with
        | FunctionDefinitionExpression funcDef ->
            let details = funcDetails funcDef
            let ownParams = loweredParams details.Parameters
            let liftedBody = liftedIn recursiveGroup (fun () -> liftBody details.Identifier ownParams (bodyOf details))
            let lowered = {
                Name = details.Identifier
                ReturnType = details.Type
                Parameters = ownParams
                Body = liftedBody
                Location = node.Location
                ModulePath = modulePath
                Visibility = details.Visibility
                RecursiveGroup = recursiveGroup
                Opens = opens
            }
            [ TopFunction lowered ]
        | StructExpression structDef ->
            [ TopStruct {
                Name = structDef.Name
                Fields = structDef.Fields
                Location = node.Location
                ModulePath = modulePath
            } ]
        | LetBindingExpression letBinding ->
            // top-level let binding -> zero-param function
            [ TopFunction {
                Name = letBinding.Name
                ReturnType = letBinding.Type
                Parameters = []
                Body = [ letBinding.Value ]
                Location = node.Location
                ModulePath = modulePath
                Visibility = letBinding.Visibility
                RecursiveGroup = []
                Opens = opens
            } ]
        | ExternDeclaration details ->
            [ TopExtern {
                Name = details.Identifier
                Symbol = details.Symbol
                Parameters = loweredParams details.Parameters
                ReturnType = details.ReturnType
                Location = node.Location
                ModulePath = modulePath
                Visibility = details.Visibility
            } ]
        | OpenDeclaration _ | ModuleDeclaration _ | LibDeclaration _ ->
            [] // declarations don't produce lowered defs
        | _ ->
            // top-level expression -> wrap in anonymous
            [ TopFunction {
                Name = "_main"
                ReturnType = Inferred
                Parameters = []
                Body = [ node ]
                Location = node.Location
                ModulePath = modulePath
                Visibility = Visibility.Public
                RecursiveGroup = []
                Opens = opens
            } ]

    nodes
    |> groupRecursive functionDetailsOf
    |> List.collect (fun group ->
        let recursiveGroup =
            match group |> List.choose functionDetailsOf with
            | first :: _ as members when first.Recursion = Recursive -> members |> List.map _.Identifier
            | _ -> []
        hoisted <- []
        let lowered = group |> List.collect (lowerNode recursiveGroup)
        (hoisted |> List.rev |> List.map TopFunction) @ lowered)
