module LambdaLifting

open Types
open Ast
open Lowered

let private loweredParams (details: FunctionDetails) =
    details.Parameters |> List.map (fun param -> let (Word word) = param.Name in { Name = word; Type = param.Type })

let private bodyOf (details: FunctionDetails) =
    let (BodyExpression body) = details.Body
    body

let rec private collectIdents (exprs: Expression list) : Set<string> =
    exprs |> List.fold (fun acc expr ->
        match expr with
        | IdentifierExpression name -> Set.add name acc
        | FunctionCallExpression functionCall ->
            let argIdents = collectIdents functionCall.Arguments
            Set.add functionCall.FunctionName acc |> Set.union argIdents
        | OperatorExpression operation ->
            collectIdents [ operation.Left; operation.Right ] |> Set.union acc
        | LetBindingExpression letBinding ->
            collectIdents [ letBinding.Value ] |> Set.union acc
        | FunctionDefinitionExpression funcDef ->
            collectIdents (bodyOf (funcDetails funcDef)) |> Set.union acc
        | NegateExpression inner
        | UnaryExpression (_, inner)
        | ConversionExpression (_, inner) ->
            collectIdents [ inner ] |> Set.union acc
        | IfExpression ifExpr ->
            collectIdents (ifExpr.Condition :: ifExpr.Then @ ifExpr.Else) |> Set.union acc
        | LiteralExpression _ -> acc
        | StructConstructExpression construct ->
            collectIdents (construct.Fields |> List.map snd) |> Set.union acc
        | FieldAccessExpression access ->
            collectIdents [ access.Target ] |> Set.union acc
        | StructExpression _ -> acc
        | ModuleDeclaration _ -> acc
        | LibDeclaration _ -> acc
        | OpenDeclaration _ -> acc
    ) Set.empty

let liftLambdas (modulePath: ModulePath) (nodes: ExpressionNode list) : TopLevelDef list =
    let mutable hoisted : LoweredFunctionDef list = []
    // nested function name -> mangled name, for the scope being lifted
    let mutable nameRewrites : Map<string, string> = Map.empty
    // mangled name -> enclosing variables it captures, passed before its own arguments
    let mutable captures : Map<string, LoweredParam list> = Map.empty

    let scoped (lift: unit -> 'a) : 'a =
        let saved = nameRewrites
        let result = lift ()
        nameRewrites <- saved
        result

    let rec liftBody (location: SourceLocation) (parentName: string) (scope: LoweredParam list) (exprs: Expression list) : Expression list =
        match exprs with
        | [] -> []
        | FunctionDefinitionExpression _ :: _ ->
            let group, rest = takeRecursiveGroup functionDetailsOf exprs
            let lifted = liftGroup location parentName scope (group |> List.choose functionDetailsOf)
            lifted @ liftBody location parentName scope rest
        | expr :: rest -> liftExpr location parentName scope expr :: liftBody location parentName scope rest

    /// Hoist a nested function, or a `let rec ... and ...` group. Group members share one set of
    /// captured variables so that calls between them can pass it along.
    and liftGroup (location: SourceLocation) (parentName: string) (scope: LoweredParam list) (members: FunctionDetails list) : Expression list =
        let mangled (details: FunctionDetails) = parentName + "$" + details.Identifier
        let recursive = members |> List.exists (fun details -> details.Recursion <> NonRecursive)
        let registerNames () =
            for details in members do
                nameRewrites <- Map.add details.Identifier (mangled details) nameRewrites
        if recursive then registerNames ()

        let idents = members |> List.map (bodyOf >> collectIdents) |> Set.unionMany
        let capturedByCallees =
            idents
            |> Seq.choose (fun name -> Map.tryFind name nameRewrites |> Option.bind (fun m -> Map.tryFind m captures))
            |> Seq.collect (List.map _.Name)
            |> Set.ofSeq
        let captured =
            scope |> List.filter (fun param -> Set.contains param.Name idents || Set.contains param.Name capturedByCallees)
        for details in members do
            captures <- Map.add (mangled details) captured captures

        for details in members do
            let allParams = captured @ loweredParams details
            let liftedBody = scoped (fun () -> liftBody location (mangled details) allParams (bodyOf details))
            hoisted <- {
                Name = mangled details
                ReturnType = details.Type
                Parameters = allParams
                Body = liftedBody
                Location = location
                ModulePath = modulePath
                Visibility = Visibility.Private
                RecursiveGroup = if recursive then members |> List.map mangled else []
            } :: hoisted

        if not recursive then registerNames ()
        members |> List.map (mangled >> IdentifierExpression)

    and liftExpr (location: SourceLocation) (parentName: string) (scope: LoweredParam list) (expr: Expression) : Expression =
        let lift = liftExpr location parentName scope
        match expr with
        | FunctionDefinitionExpression funcDef ->
            liftGroup location parentName scope [ funcDetails funcDef ] |> List.head

        | LetBindingExpression letBinding ->
            LetBindingExpression { letBinding with Value = lift letBinding.Value }

        | FunctionCallExpression functionCall ->
            let rewrittenName = Map.tryFind functionCall.FunctionName nameRewrites |> Option.defaultValue functionCall.FunctionName
            let extraArgs =
                Map.tryFind rewrittenName captures
                |> Option.defaultValue []
                |> List.map (fun param -> IdentifierExpression param.Name)
            FunctionCallExpression { FunctionName = rewrittenName; Arguments = extraArgs @ List.map lift functionCall.Arguments }

        | OperatorExpression operation ->
            OperatorExpression { operation with Left = lift operation.Left; Right = lift operation.Right }

        | NegateExpression inner -> NegateExpression (lift inner)

        | UnaryExpression (operator, inner) -> UnaryExpression (operator, lift inner)

        | ConversionExpression (target, inner) -> ConversionExpression (target, lift inner)

        | IfExpression ifExpr ->
            IfExpression {
                Condition = lift ifExpr.Condition
                Then = scoped (fun () -> liftBody location parentName scope ifExpr.Then)
                Else = scoped (fun () -> liftBody location parentName scope ifExpr.Else)
            }

        | StructConstructExpression construct ->
            let fields = construct.Fields |> List.map (fun (name, value) -> name, lift value)
            StructConstructExpression { construct with Fields = fields }

        | FieldAccessExpression access ->
            FieldAccessExpression { access with Target = lift access.Target }

        | other -> other

    let topDefs =
        nodes
        |> groupRecursive (fun (node: ExpressionNode) -> functionDetailsOf node.Expr)
        |> List.collect (fun group ->
            let recursiveGroup =
                match group |> List.choose (fun node -> functionDetailsOf node.Expr) with
                | first :: _ as members when first.Recursion = Recursive -> members |> List.map _.Identifier
                | _ -> []
            group |> List.collect (fun node ->
            match node.Expr with
            | FunctionDefinitionExpression funcDef ->
                let details = funcDetails funcDef
                let ownParams = loweredParams details
                let liftedBody = scoped (fun () -> liftBody node.Location details.Identifier ownParams (bodyOf details))
                let lowered = {
                    Name = details.Identifier
                    ReturnType = details.Type
                    Parameters = ownParams
                    Body = liftedBody
                    Location = node.Location
                    ModulePath = modulePath
                    Visibility = details.Visibility
                    RecursiveGroup = recursiveGroup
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
                    Visibility = Visibility.Public
                    RecursiveGroup = []
                } ]
            | OpenDeclaration parts ->
                [ TopOpen parts ]
            | ModuleDeclaration _ | LibDeclaration _ ->
                [] // declarations don't produce lowered defs
            | other ->
                // top-level expression -> wrap in anonymous
                [ TopFunction {
                    Name = "_main"
                    ReturnType = Inferred
                    Parameters = []
                    Body = [ other ]
                    Location = node.Location
                    ModulePath = modulePath
                    Visibility = Visibility.Public
                    RecursiveGroup = []
                } ]))

    // hoisted fns come first (dependencies before dependents)
    (hoisted |> List.rev |> List.map TopFunction) @ topDefs
