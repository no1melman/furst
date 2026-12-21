/// A slice of an array in a function's frame can't leave that function (ADR-0007.4p)
module Locality

open Types
open Ast
open Lowered

/// Parameter and return types, by full name
type Signatures = Map<string, TypeDefinitions list * TypeDefinitions>

type private Known =
    { Structs: Map<string, (string * TypeDefinitions) list>
      Signatures: Signatures }

/// What a value views in the current frame
type private View =
    | Array of name: string
    | Fields of Map<string, View> // a struct built here: only the fields that view something

type private Locals = Map<string, View>

let rec private arrayIn (view: View) : string =
    match view with
    | Array name -> name
    | Fields fields -> fields |> Map.toSeq |> Seq.head |> snd |> arrayIn

let rec private merge (first: View option) (second: View option) : View option =
    match first, second with
    | Some (Fields left), Some (Fields right) ->
        Seq.append (Map.keys left) (Map.keys right)
        |> Seq.distinct
        |> Seq.choose (fun name -> merge (Map.tryFind name left) (Map.tryFind name right) |> Option.map (fun view -> name, view))
        |> Map.ofSeq
        |> Fields
        |> Some
    | Some (Array name), _ | _, Some (Array name) -> Some (Array name)
    | Some view, None | None, Some view -> Some view
    | None, None -> None

let rec private holdsSlice (known: Known) (typeDef: TypeDefinitions) : bool =
    match typeDef with
    | Applied (UserDefined SliceType, _) -> true
    | FixedArray (element, _) -> holdsSlice known element
    | UserDefined name ->
        match Map.tryFind name known.Structs with
        | Some fields -> fields |> List.exists (snd >> holdsSlice known)
        | None -> true // a dependency's struct: its manifest has no fields
    | _ -> false

let private signatureOf (known: Known) (call: FunctionCall) =
    match Intrinsics.trySignature call.FunctionName with
    | Some signature -> Some (Intrinsics.instantiate signature call.TypeArgs)
    | None -> Map.tryFind call.FunctionName known.Signatures

let private describeArray (array: ExpressionNode) : string =
    let rec path node =
        match node.Expr with
        | IdentifierExpression name -> Some name
        | FieldAccessExpression access -> path access.Target |> Option.map (fun target -> $"{target}.{access.FieldName}")
        | _ -> None
    match path array with
    | Some name -> $"'{name}'"
    | None -> $"the array from {Pipeline.formatLocation array.Location}"

let private (|SliceOfArray|_|) (name: string) =
    match Intrinsics.trySliceOperation name with
    | Some Intrinsics.OfArray -> Some ()
    | _ -> None

let rec private viewOf (known: Known) (locals: Locals) (node: ExpressionNode) : View option =
    let viewAs typeDef value =
        match holdsSlice known typeDef with
        | true -> viewOf known locals value
        | false -> None
    match node.Expr with
    | IdentifierExpression name -> Map.tryFind name locals
    | LetBindingExpression binding -> viewOf known locals binding.Value
    | FunctionCallExpression { FunctionName = SliceOfArray; Arguments = [ array ] } -> Some (Array (describeArray array))
    | FunctionCallExpression call ->
        match signatureOf known call with
        | Some (parameters, returnType) when holdsSlice known returnType ->
            List.zip parameters call.Arguments
            |> List.tryPick (fun (typeDef, argument) -> viewAs typeDef argument)
            |> Option.map (arrayIn >> Array)
        | _ -> None
    | StructConstructExpression construct ->
        let fieldTypes = Map.find construct.TypeName known.Structs |> Map.ofList
        let views =
            construct.Fields
            |> List.choose (fun (name, value) -> viewAs (Map.find name fieldTypes) value |> Option.map (fun view -> name, view))
        match views with
        | [] -> None
        | _ -> Some (Fields (Map.ofList views))
    | ArrayExpression elements -> elements |> List.tryPick (viewOf known locals) |> Option.map (arrayIn >> Array)
    | FieldAccessExpression access ->
        match viewOf known locals access.Target with
        | Some (Fields fields) -> Map.tryFind access.FieldName fields
        | view -> view
    | IfExpression ifExpr ->
        let viewOfBody body = List.tryLast body |> Option.bind (viewOf known (bindLets known locals body))
        merge (viewOfBody ifExpr.Then) (viewOfBody ifExpr.Else)
    | _ -> None

and private bindLets (known: Known) (locals: Locals) (body: ExpressionNode list) : Locals =
    body
    |> List.fold (fun locals node ->
        match node.Expr with
        | LetBindingExpression binding ->
            match viewOf known locals binding.Value with
            | Some view when holdsSlice known binding.Type -> Map.add binding.Name view locals
            | _ -> Map.remove binding.Name locals
        | _ -> locals) locals

let private fullName (fn: LoweredFunctionDef) =
    let (ModulePath parts) = fn.ModulePath
    SymbolTable.qualifiedKey (parts @ [ fn.Name ])

let private checkFunction (known: Known) (fn: LoweredFunctionDef) : string option =
    let name = fn.Name.Split('$') |> Array.last
    let returned (array: string) (location: SourceLocation) =
        $"'{name}' can't return a slice of {array} at {Pipeline.formatLocation location}: the array is gone once '{name}' returns; return the array instead"
    let passedOn (array: string) (location: SourceLocation) =
        $"'{name}' can't pass a slice of {array} to its own tail call at {Pipeline.formatLocation location}: the next round reuses the array's memory; make the array and the slice outside '{name}'"
    let rec escape (locals: Locals) (body: ExpressionNode list) =
        let locals = bindLets known locals body
        match List.tryLast body with
        | None -> None
        | Some { Expr = IfExpression ifExpr } -> [ ifExpr.Then; ifExpr.Else ] |> List.tryPick (escape locals)
        | Some { Expr = FunctionCallExpression call } when call.FunctionName = fullName fn ->
            List.zip fn.Parameters call.Arguments
            |> List.filter (fun (param, _) -> holdsSlice known param.Type)
            |> List.tryPick (fun (_, argument) ->
                viewOf known locals argument |> Option.map (fun view -> passedOn (arrayIn view) argument.Location))
        | Some value when holdsSlice known fn.ReturnType ->
            viewOf known locals value |> Option.map (fun view -> returned (arrayIn view) value.Location)
        | Some _ -> None
    escape Map.empty fn.Body

/// Names must be full paths by now; `dependencies` are the signatures from manifests
let check (dependencies: Signatures) (defs: TopLevelDef list) : Result<unit, string> =
    let structs =
        defs
        |> List.choose (function
            | TopStruct s ->
                let (ModulePath parts) = s.ModulePath
                Some (SymbolTable.qualifiedKey (parts @ [ s.Name ]), s.Fields)
            | _ -> None)
        |> Map.ofList
    let functions = defs |> List.choose (function TopFunction fn -> Some fn | _ -> None)
    let signatures =
        functions
        |> List.fold (fun known fn -> Map.add (fullName fn) (fn.Parameters |> List.map _.Type, fn.ReturnType) known) dependencies
    match functions |> List.tryPick (checkFunction { Structs = structs; Signatures = signatures }) with
    | Some message -> Error message
    | None -> Ok ()
