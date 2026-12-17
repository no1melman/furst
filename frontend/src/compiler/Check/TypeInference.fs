/// Hindley-Milner type inference (Algorithm W)
///
/// The goal: given an expression with unknown types, figure out what every type must be.
///
/// How it works:
/// 1. Every unknown type gets a fresh "type variable" (a placeholder like t0, t1, t2)
/// 2. We walk the expression tree and generate constraints:
///    - A literal `42` constrains its type to `i32`
///    - An operator `x + y` constrains both sides to be the same type
///    - A function call `add 1 2` constrains the args to match the function's param types
/// 3. We solve constraints by "unification" — if t0 must be i32 and t0 must equal t1,
///    then t1 is also i32. This produces a "substitution" (a map from variables to types).
/// 4. We apply the substitution to replace all solved variables with concrete types.
///
/// Source ordering matters: we process top-level definitions in the order they appear
/// in the source file. When we infer function A's type, we add it to the environment.
/// When function B calls A, we already know A's type. This is the same model as F#.
module TypeInference

open Types
open Ast

// -- Type representation for inference --
// These are internal to the inference engine. The rest of the compiler uses TypeDefinitions.

/// A type variable — a placeholder for an unknown type, identified by a unique integer.
/// During inference, we try to solve what each variable must be.
type TypeVar = TypeVar of int

/// The types we reason about during inference.
/// TVar is the key innovation — it represents "I don't know yet, but I'll figure it out".
type InferType =
    | TVar of TypeVar       // unknown, to be solved by unification
    | TCon of string        // primitive keyword (i32) or fully qualified type name (Geo.Point, List)
    | TApp of InferType * InferType  // List<i32> = TApp (TCon "List", TCon "i32"); curried (ADR-0010 §2)
    | TFun of parameters: InferType list * returns: InferType  // param list until Epic 13 (ADR-0010.2p)
    | TGeneric of GenericSignature  // every call gets its own type variables
    | TSize of int64        // i32[4] = TApp (TApp (TCon "[]", TCon "i32"), TSize 4L), so a size unifies like a type

let tI8 = TCon "i8"
let tI16 = TCon "i16"
let tI32 = TCon "i32"
let tI64 = TCon "i64"
let tU8 = TCon "u8"
let tU16 = TCon "u16"
let tU32 = TCon "u32"
let tU64 = TCon "u64"
let tFloat = TCon "float"
let tDouble = TCon "double"
let tBool = TCon "bool"
let tChar = TCon "char"
let tString = TCon "string"
let tUnit = TCon "unit"

let [<Literal>] private ArrayConstructor = "[]"

let tArray (element: InferType) (size: InferType) = TApp (TApp (TCon ArrayConstructor, element), size)

// -- Substitution --
// A substitution maps type variables to their solved types.
// Example: { t0 -> i32, t1 -> i32 } means "wherever you see t0 or t1, it's actually i32"

type Substitution = Map<TypeVar, InferType>

let emptySubst : Substitution = Map.empty

/// Apply a substitution to a type — replace any solved variables with their concrete types.
/// This is recursive because a variable might map to another variable that's also solved.
let rec applySubst (subst: Substitution) (inferType: InferType) : InferType =
    match inferType with
    | TVar typeVar ->
        match Map.tryFind typeVar subst with
        | Some resolved -> applySubst subst resolved  // follow the chain
        | None -> inferType  // unsolved, leave as-is
    | TFun (parameters, returnType) ->
        // apply to all parts of a function type
        TFun (parameters |> List.map (applySubst subst), applySubst subst returnType)
    | TApp (head, argument) -> TApp (applySubst subst head, applySubst subst argument)
    | TCon _ | TGeneric _ | TSize _ -> inferType

/// Compose two substitutions: first apply s1, then s2.
/// The result is a single substitution that does both.
let composeSubst (s1: Substitution) (s2: Substitution) : Substitution =
    // apply s1 to all types in s2, then merge with s1
    let applied = s2 |> Map.map (fun _ inferType -> applySubst s1 inferType)
    Map.fold (fun acc key value -> Map.add key value acc) applied s1

// -- Occurs check --
// Prevents infinite types like t0 = List<t0>.
// If we're trying to unify t0 with something that contains t0, that's an error.

let rec occursIn (typeVar: TypeVar) (inferType: InferType) : bool =
    match inferType with
    | TVar otherVar -> typeVar = otherVar
    | TFun (parameters, returnType) ->
        parameters |> List.exists (occursIn typeVar) || occursIn typeVar returnType
    | TApp (head, argument) -> occursIn typeVar head || occursIn typeVar argument
    | TCon _ | TGeneric _ | TSize _ -> false

// -- Unification --
// The core of type inference. Given two types that must be equal,
// figure out what substitution makes them equal.
//
// Examples:
//   unify(i32, i32) = {} — already equal, nothing to do
//   unify(t0, i32) = {t0 -> i32} — t0 must be i32
//   unify(t0, t1) = {t0 -> t1} — t0 and t1 are the same (we pick one)
//   unify(i32, string) = Error — can never be equal

/// `TApp (TApp (Result, E), i32)` → (Result, [E; i32])
let private spine (inferType: InferType) : InferType * InferType list =
    let rec loop t args =
        match t with
        | TApp (head, argument) -> loop head (argument :: args)
        | _ -> t, args
    loop inferType []

let rec inferTypeName (inferType: InferType) : string =
    match inferType with
    | TVar (TypeVar n) -> $"'t{n}"
    | TCon name -> name
    | TSize size -> string size
    | TApp (TApp (TCon ArrayConstructor, element), TVar _) -> $"{inferTypeName element}[_]"
    | TApp (TApp (TCon ArrayConstructor, element), size) -> $"{inferTypeName element}[{inferTypeName size}]"
    | TApp _ ->
        let head, args = spine inferType
        let argStr = args |> List.map inferTypeName |> String.concat ", "
        $"{inferTypeName head}<{argStr}>"
    | TFun (parameters, returns) ->
        let paramStr = parameters |> List.map inferTypeName |> String.concat ", "
        $"({paramStr}) -> {inferTypeName returns}"
    | TGeneric signature ->
        let paramStr = signature.Parameters |> List.map typeName |> String.concat ", "
        $"({paramStr}) -> {typeName signature.ReturnType}"

let formatType = inferTypeName

type TypeError = {
    Message: string
    Expected: InferType
    Actual: InferType
    Location: SourceLocation option
}

/// Attach a location to an error that has none yet, so the innermost expression wins
let withLocation (loc: SourceLocation) (result: Result<'a, TypeError>) =
    match result with
    | Ok x -> Ok x
    | Error e when e.Location.IsNone -> Error { e with Location = Some loc }
    | Error e -> Error e

let formatTypeError (error: TypeError) : string =
    let locStr =
        match error.Location with
        | Some loc ->
            let (Line line) = loc.StartLine
            let (Column col) = loc.StartCol
            $" at line {line}, column {col}"
        | None -> ""
    $"type error: {error.Message}{locStr}"

/// Try to make two types equal. Returns a substitution that achieves this, or an error.
let rec unify (type1: InferType) (type2: InferType) : Result<Substitution, TypeError> =
    match type1, type2 with
    // already the same type — nothing to do
    | type1, type2 when type1 = type2 -> Result.Ok emptySubst

    // one side is a variable — bind it to the other side
    // this is where types actually get "solved"
    | TVar typeVar, otherType | otherType, TVar typeVar ->
        if occursIn typeVar otherType then
            Result.Error { Message = "infinite type"; Expected = type1; Actual = type2; Location = None }
        else
            Result.Ok (Map.ofList [ typeVar, otherType ])

    // both are function types — unify parameter-by-parameter and return types
    | TFun (params1, return1), TFun (params2, return2) ->
        if params1.Length <> params2.Length then
            Result.Error {
                Message = $"function arity mismatch: expected {params1.Length} params, got {params2.Length}"
                Expected = type1; Actual = type2; Location = None
            }
        else
            // unify each pair (param1 with param1, param2 with param2, ... , return with return)
            // accumulate substitutions — each unification can solve variables used by later pairs
            let allPairs = (List.zip params1 params2) @ [ (return1, return2) ]
            allPairs |> List.fold (fun acc (left, right) ->
                match acc with
                | Result.Error err -> Result.Error err
                | Ok subst ->
                    // apply what we've solved so far before unifying the next pair
                    let left' = applySubst subst left
                    let right' = applySubst subst right
                    match unify left' right' with
                    | Result.Error err -> Result.Error err
                    | Ok newSubst -> Result.Ok (composeSubst newSubst subst)
            ) (Result.Ok emptySubst)

    | TApp (head1, argument1), TApp (head2, argument2) ->
        match unify head1 head2 with
        | Result.Error _ -> Result.Error { Message = $"type mismatch: expected {inferTypeName type1}, got {inferTypeName type2}"; Expected = type1; Actual = type2; Location = None }
        | Ok headSubst ->
            match unify (applySubst headSubst argument1) (applySubst headSubst argument2) with
            | Result.Error _ -> Result.Error { Message = $"type mismatch: expected {inferTypeName type1}, got {inferTypeName type2}"; Expected = type1; Actual = type2; Location = None }
            | Ok argumentSubst -> Result.Ok (composeSubst argumentSubst headSubst)

    // two different concrete types — can never be equal
    | _ ->
        Result.Error { Message = $"type mismatch: expected {inferTypeName type1}, got {inferTypeName type2}"; Expected = type1; Actual = type2; Location = None }

// -- Fresh type variable generator --
// Each call to freshVar() returns a new unique type variable.
// We reset between compilation units to keep variable numbers small.

// thread-local: files are inferred in parallel (Compiler.compileFiles)
let private nextVar = new System.Threading.ThreadLocal<int>(fun () -> 0)

let freshVar () : InferType =
    let current = nextVar.Value
    nextVar.Value <- current + 1
    TVar (TypeVar current)

/// Operand requirements that can only be checked once a type variable is solved,
/// e.g. `let f x y = x + y` followed by `f true false`.
type TypeClass =
    | Numeric
    | SignedNumeric
    | Integer
    | Comparable
    | Sized
    | ConvertibleTo of TypeDefinitions

type DeferredConstraint = {
    Class: TypeClass
    Context: string
    Type: InferType
    Location: SourceLocation
}

let private deferred = new System.Threading.ThreadLocal<DeferredConstraint list>(fun () -> [])

/// A function defined inside another, under the name lambda lifting gives it (`outer$inner`)
type NestedFunction = {
    Name: string
    Parameters: string list
    ParamTypes: InferType list
    ReturnType: InferType
    LocalEnv: Map<string, InferType>
}

let private nestedFunctions = new System.Threading.ThreadLocal<NestedFunction list>(fun () -> [])
let private enclosingFunction = new System.Threading.ThreadLocal<string>(fun () -> "")
/// Type of each let binding, keyed by the binding's location (unique per binding)
let private boundLets = new System.Threading.ThreadLocal<(SourceLocation * InferType) list>(fun () -> [])
/// Each call to a generic function: its location, the function's signature and its type arguments
let private genericCalls = new System.Threading.ThreadLocal<(SourceLocation * GenericSignature * InferType list) list>(fun () -> [])

let resetVars () =
    nextVar.Value <- 0
    deferred.Value <- []
    nestedFunctions.Value <- []
    boundLets.Value <- []
    genericCalls.Value <- []

/// Remove and return the type arguments of generic calls inferred since the last call
let takeGenericCalls () : (SourceLocation * GenericSignature * InferType list) list =
    let found = genericCalls.Value
    genericCalls.Value <- []
    List.rev found

/// Remove and return the let binding types inferred since the last call
let takeLetTypes () : (SourceLocation * InferType) list =
    let found = boundLets.Value
    boundLets.Value <- []
    found

/// Remove and return nested functions inferred since the last call
let takeNestedFunctions () : NestedFunction list =
    let found = nestedFunctions.Value
    nestedFunctions.Value <- []
    List.rev found

/// Remove and return constraints recorded since the last call
let takeDeferred () : DeferredConstraint list =
    let pending = deferred.Value
    deferred.Value <- []
    List.rev pending

// -- Type environment --
// Maps variable/function names to their types.
// Built up as we process definitions top-to-bottom.
// When we see `let add x y = x + y`, we add `add -> (t0, t0) -> t0` to the env.
// When we later see `add 1 2`, we look up `add` and unify with the argument types.

type TypeEnv = Map<string, InferType>

// -- Convert TypeDefinitions to InferType --

let rec private withTypeParams (typeParams: Map<string, InferType>) (td: TypeDefinitions) : InferType option =
    match td with
    | Inferred -> None
    | UserDefined name -> Some (TCon name)
    | Applied (head, args) ->
        withTypeParams typeParams head
        |> Option.map (fun headType ->
            args |> List.fold (fun acc arg -> TApp (acc, withTypeParams typeParams arg |> Option.defaultWith freshVar)) headType)
    | Size size -> Some (TSize size)
    | FixedArray (element, size) ->
        let typeOf = withTypeParams typeParams >> Option.defaultWith freshVar
        Some (tArray (typeOf element) (typeOf size))
    | TypeParam name ->
        match Map.tryFind name typeParams with
        | Some typeArg -> Some typeArg
        | None -> invalidOp $"internal compiler error: type parameter '{name}' reached inference (rejected by StructResolver until EPICS 8.3)"
    | primitive -> Some (TCon (typeName primitive))

/// None for no annotation (`Inferred`); a hole inside an application (`List<_>`) becomes a fresh variable
let fromTypeDefinition (td: TypeDefinitions) : InferType option = withTypeParams Map.empty td

/// A function type as one call sees it, and the type arguments still to be solved
let private instantiate (fnType: InferType) : InferType * InferType list =
    match fnType with
    | TGeneric signature ->
        let typeArgs = signature.TypeParams |> List.map (fun name -> name, freshVar ())
        let typeOf = withTypeParams (Map.ofList typeArgs) >> Option.defaultWith freshVar
        TFun (List.map typeOf signature.Parameters, typeOf signature.ReturnType), List.map snd typeArgs
    | _ -> fnType, []

type StructInfo = {
    Name: string
    Fields: (string * InferType) list
}

/// Most recently declared first, so field-name lookup on an unknown type picks the latest struct (as F# does).
type StructEnv = StructInfo list

let private typeError message expected actual : Result<'a, TypeError> =
    Result.Error { Message = message; Expected = expected; Actual = actual; Location = None }

/// Unify an inferred type with an explicit annotation, if there is one.
let unifyAnnotation (context: string) (annotation: TypeDefinitions) (actual: InferType) : Result<Substitution, TypeError> =
    match fromTypeDefinition annotation with
    | None -> Result.Ok emptySubst
    | Some expected ->
        match unify expected actual with
        | Ok subst -> Result.Ok subst
        | Result.Error _ ->
            typeError $"{context} is annotated as {formatType expected} but has type {formatType actual}" expected actual

let private inferStructConstruct (inferValue: TypeEnv -> ExpressionNode -> Result<InferType * Substitution, TypeError>)
                                 (structs: StructEnv) (env: TypeEnv) (construct: StructConstruct) =
    match structs |> List.tryFind (fun s -> s.Name = construct.TypeName) with
    | None -> typeError $"unknown struct type '{construct.TypeName}'" (freshVar ()) (freshVar ())
    | Some info ->
        let structType = TCon info.Name
        let given = construct.Fields |> List.map fst
        let declared = info.Fields |> List.map fst
        let duplicate = given |> List.countBy id |> List.tryFind (fun (_, count) -> count > 1)
        let unknown = given |> List.tryFind (fun name -> not (List.contains name declared))
        let missing = declared |> List.filter (fun name -> not (List.contains name given))
        match duplicate, unknown, missing with
        | Some (name, _), _, _ -> typeError $"field '{name}' is given more than once in '{info.Name}'" structType structType
        | _, Some name, _ -> typeError $"struct '{info.Name}' has no field '{name}'" structType structType
        | _, _, (_ :: _ as names) ->
            let list = names |> List.map (sprintf "'%s'") |> String.concat ", "
            typeError $"missing field(s) {list} in '{info.Name}'" structType structType
        | None, None, [] ->
            construct.Fields
            |> List.fold (fun acc (name, value) ->
                match acc with
                | Result.Error err -> Result.Error err
                | Ok subst ->
                    let env' = env |> Map.map (fun _ t -> applySubst subst t)
                    match inferValue env' value with
                    | Result.Error err -> Result.Error err
                    | Ok (valueType, valueSubst) ->
                        let subst' = composeSubst valueSubst subst
                        let expected = info.Fields |> List.find (fun (n, _) -> n = name) |> snd
                        let actual = applySubst subst' valueType
                        match unify expected actual with
                        | Ok unifySubst -> Result.Ok (composeSubst unifySubst subst')
                        | Result.Error _ ->
                            typeError $"field '{name}' of '{info.Name}' expects {formatType expected}, got {formatType actual}" expected actual |> withLocation value.Location
            ) (Result.Ok emptySubst)
            |> Result.map (fun subst -> structType, subst)

let private inferElements (inferValue: TypeEnv -> ExpressionNode -> Result<InferType * Substitution, TypeError>)
                          (env: TypeEnv) (elements: ExpressionNode list) : Result<InferType * Substitution, TypeError> =
    let unifyElement (elementType, subst) (element: ExpressionNode) =
        inferValue (env |> Map.map (fun _ t -> applySubst subst t)) element
        |> Result.bind (fun (actual, valueSubst) ->
            let subst' = composeSubst valueSubst subst
            let expected, actual = applySubst subst' elementType, applySubst subst' actual
            match unify expected actual with
            | Ok unifySubst -> Result.Ok (applySubst unifySubst expected, composeSubst unifySubst subst')
            | Result.Error _ ->
                typeError $"array elements must have the same type, got {formatType expected} and {formatType actual}" expected actual
                |> withLocation element.Location)
    elements
    |> List.fold (fun acc element -> acc |> Result.bind (fun found -> unifyElement found element)) (Result.Ok (freshVar (), emptySubst))

let private inferFieldAccess (structs: StructEnv) (targetType: InferType) (subst: Substitution) (fieldName: string) =
    let fieldOf (info: StructInfo) = info.Fields |> List.tryFind (fun (n, _) -> n = fieldName) |> Option.map snd
    match applySubst subst targetType with
    | TCon name when (tryPrimitiveType name).IsNone ->
        match structs |> List.tryFind (fun s -> s.Name = name) |> Option.bind fieldOf with
        | Some fieldType -> Result.Ok (fieldType, subst)
        | None -> typeError $"struct '{name}' has no field '{fieldName}'" (TCon name) (TCon name)
    | TVar _ as unknown ->
        match structs |> List.tryFind (fieldOf >> Option.isSome) with
        | None -> typeError $"no struct has a field named '{fieldName}'" unknown unknown
        | Some info ->
            match unify unknown (TCon info.Name) with
            | Result.Error err -> Result.Error err
            | Ok unifySubst -> Result.Ok ((fieldOf info).Value, composeSubst unifySubst subst)
    | other -> typeError $"cannot access field '{fieldName}' on non-struct type {formatType other}" other other

let private isInteger (t: InferType) =
    match t with
    | TCon ("i8" | "i16" | "i32" | "i64" | "u8" | "u16" | "u32" | "u64") -> true
    | _ -> false

let private isFloatingPoint (t: InferType) =
    match t with
    | TCon ("float" | "double") -> true
    | _ -> false

let private isSigned (t: InferType) =
    match t with
    | TCon ("i8" | "i16" | "i32" | "i64" | "float" | "double") -> true
    | _ -> false

let private satisfies (cls: TypeClass) (t: InferType) : bool =
    match cls with
    | Numeric -> isInteger t || isFloatingPoint t
    | SignedNumeric -> isSigned t
    | Integer -> isInteger t
    | Comparable -> isInteger t || isFloatingPoint t || t = tChar || t = tBool
    | Sized -> t <> tUnit
    | ConvertibleTo target ->
        match fromTypeDefinition target with
        | Some (TCon ("bool" | "string")) | None -> false
        | Some targetType ->
            isInteger t || isFloatingPoint t || t = tChar || (t = tBool && isInteger targetType)

let private classError (cls: TypeClass) (context: string) (t: InferType) : TypeError =
    let message =
        match cls with
        | Numeric -> $"{context} needs a numeric type, got {inferTypeName t}"
        | SignedNumeric -> $"{context} needs a signed numeric type, got {inferTypeName t}"
        | Integer -> $"{context} needs an integer type, got {inferTypeName t}"
        | Comparable -> $"{context} needs a number, char or bool, got {inferTypeName t}"
        | Sized -> context
        | ConvertibleTo target -> $"cannot convert {inferTypeName t} to {typeName target}"
    { Message = message; Expected = t; Actual = t; Location = None }

/// Check a requirement now, or defer it if the type is still unknown
let private requireClass (location: SourceLocation) (cls: TypeClass) (context: string) (t: InferType) : Result<unit, TypeError> =
    match t with
    | TVar _ ->
        deferred.Value <- { Class = cls; Context = context; Type = t; Location = location } :: deferred.Value
        Ok ()
    | _ when satisfies cls t -> Ok ()
    | _ -> Error (classError cls context t)

/// Re-check deferred constraints once all type variables are solved.
/// Variables that stay unsolved default to i32, which satisfies every class.
let checkDeferred (subst: Substitution) (constraint': DeferredConstraint) : Result<unit, TypeError> =
    match applySubst subst constraint'.Type with
    | TVar _ -> Ok ()
    | resolved when satisfies constraint'.Class resolved -> Ok ()
    | resolved -> Error { classError constraint'.Class constraint'.Context resolved with Location = Some constraint'.Location }

let operatorSymbol (operator: Operator) : string =
    match operator with
    | Add -> "+"
    | Subtract -> "-"
    | Multiply -> "*"
    | Divide -> "/"
    | Remainder -> "%"
    | Equal -> "="
    | NotEqual -> "<>"
    | Less -> "<"
    | Greater -> ">"
    | LessOrEqual -> "<="
    | GreaterOrEqual -> ">="
    | LogicalAnd -> "&&"
    | LogicalOr -> "||"
    | BitwiseAnd -> "&&&"
    | BitwiseOr -> "|||"
    | BitwiseXor -> "^^^"
    | ShiftLeft -> "<<<"
    | ShiftRight -> ">>>"

let private operandClass (operator: Operator) : TypeClass option =
    match operator with
    | Add | Subtract | Multiply | Divide | Remainder -> Some Numeric
    | Equal | NotEqual | Less | Greater | LessOrEqual | GreaterOrEqual -> Some Comparable
    | BitwiseAnd | BitwiseOr | BitwiseXor | ShiftLeft | ShiftRight -> Some Integer
    | LogicalAnd | LogicalOr -> None

let private requireType (expected: InferType) (context: string) (actual: InferType) : Result<Substitution, TypeError> =
    unify expected actual
    |> Result.mapError (fun _ ->
        { Message = $"{context} needs {inferTypeName expected}, got {inferTypeName actual}"
          Expected = expected; Actual = actual; Location = None })

/// The first argument whose type can't match the corresponding parameter, if arities agree
let private mismatchedArgument (fnType: InferType) (argTypes: InferType list) (arguments: ExpressionNode list) : ExpressionNode option =
    let rec firstMismatch subst pairs =
        match pairs with
        | [] -> None
        | ((paramType, argType), argument) :: rest ->
            match unify (applySubst subst paramType) (applySubst subst argType) with
            | Ok next -> firstMismatch (composeSubst next subst) rest
            | Result.Error _ -> Some argument
    match fnType with
    | TFun (paramTypes, _) when paramTypes.Length = argTypes.Length ->
        firstMismatch emptySubst (List.zip (List.zip paramTypes argTypes) arguments)
    | _ -> None

// -- Algorithm W: infer the type of an expression --
// Given a type environment and an expression, returns:
//   - The inferred type of the expression
//   - A substitution of solved type variables
//
// The substitution accumulates as we walk the tree — each sub-expression
// might solve variables that constrain later sub-expressions.

let rec infer (structs: StructEnv) (env: TypeEnv) (node: ExpressionNode) : Result<InferType * Substitution, TypeError> =
    inferNode structs env node |> withLocation node.Location

and private inferNode (structs: StructEnv) (env: TypeEnv) (node: ExpressionNode) : Result<InferType * Substitution, TypeError> =
    match node.Expr with
    // Literals have known types — no inference needed
    | LiteralExpression lit ->
        let inferredType =
            match lit with
            | IntLiteral _ -> tI32
            | FloatLiteral _ -> tDouble
            | StringLiteral _ -> tString
            | BoolLiteral _ -> tBool
            | CharLiteral _ -> tChar
            | BytesLiteral _ -> TApp (TCon SliceType, tU8)
            | Float32Literal _ -> tFloat
            | SizedIntLiteral (_, kind) -> fromTypeDefinition kind |> Option.defaultValue tI32
            | UnitLiteral -> tUnit
        Result.Ok (inferredType, emptySubst)

    // Identifiers — look up the name in the environment
    // If found, that's the type. If not, assign a fresh variable (external/unknown).
    | IdentifierExpression name ->
        match Map.tryFind name env with
        | Some inferredType -> Result.Ok (inferredType, emptySubst)
        | None -> Result.Ok (freshVar (), emptySubst)

    // Operators — both sides must be the same type, result is that type
    // e.g. `x + y` constrains x and y to be equal, and the result matches
    | OperatorExpression operation ->
        match infer structs env operation.Left with
        | Result.Error err -> Result.Error err
        | Ok (leftType, leftSubst) ->
            // apply leftSubst to env before inferring right side — left might have solved variables
            let env' = env |> Map.map (fun _ inferType -> applySubst leftSubst inferType)
            match infer structs env' operation.Right with
            | Result.Error err -> Result.Error err
            | Ok (rightType, rightSubst) ->
                let combinedSubst = composeSubst rightSubst leftSubst
                let leftType' = applySubst combinedSubst leftType
                let rightType' = applySubst combinedSubst rightType
                let context = $"operator '{operatorSymbol operation.Operator}'"
                match operation.Operator with
                | LogicalAnd | LogicalOr ->
                    match requireType tBool context leftType' with
                    | Result.Error err -> Result.Error err
                    | Ok leftBoolSubst ->
                        match requireType tBool context (applySubst leftBoolSubst rightType') with
                        | Result.Error err -> Result.Error err
                        | Ok rightBoolSubst ->
                            Result.Ok (tBool, composeSubst rightBoolSubst (composeSubst leftBoolSubst combinedSubst))
                | _ ->
                    match unify leftType' rightType' with
                    | Result.Error _ ->
                        Result.Error {
                            Message = $"type mismatch: {context} needs both operands of the same type, got {inferTypeName leftType'} and {inferTypeName rightType'} (there are no implicit conversions; convert one side, e.g. i64 x)"
                            Expected = leftType'; Actual = rightType'; Location = None }
                    | Ok unifySubst ->
                        let finalSubst = composeSubst unifySubst combinedSubst
                        let operandType = applySubst finalSubst leftType'
                        let check =
                            match operandClass operation.Operator with
                            | Some cls -> requireClass node.Location cls context operandType
                            | None -> Ok ()
                        match check, operandClass operation.Operator with
                        | Result.Error err, _ -> Result.Error err
                        | Ok (), Some Comparable -> Result.Ok (tBool, finalSubst)
                        | Ok (), _ -> Result.Ok (operandType, finalSubst)

    | FunctionCallExpression { FunctionName = IgnoreFunction; Arguments = [ argument ] } when not (Map.containsKey IgnoreFunction env) ->
        infer structs env argument |> Result.map (fun (_, subst) -> tUnit, subst)

    // Function calls — infer arg types, then unify with the function's signature
    // e.g. `add 1 2` → infer args [i32, i32], look up add, unify
    | FunctionCallExpression functionCall ->
        let returnTypeVar = freshVar ()  // the return type is unknown until we unify

        // infer each argument's type, accumulating substitutions
        let argResults =
            functionCall.Arguments |> List.fold (fun acc arg ->
                match acc with
                | Result.Error err -> Result.Error err
                | Ok (types, subst, env') ->
                    match infer structs env' arg with
                    | Result.Error err -> Result.Error err
                    | Ok (argType, argSubst) ->
                        let newSubst = composeSubst argSubst subst
                        let newEnv = env' |> Map.map (fun _ inferType -> applySubst argSubst inferType)
                        Result.Ok (types @ [argType], newSubst, newEnv)
            ) (Result.Ok ([], emptySubst, env))

        match argResults with
        | Result.Error err -> Result.Error err
        | Ok (argTypes, argSubst, _) ->
            match Map.tryFind functionCall.FunctionName env with
            | Some fnType ->
                // we know the function — build an expected type from the args and unify
                let expectedType = TFun (argTypes, returnTypeVar)
                let fnType', typeArgs = fnType |> applySubst argSubst |> instantiate
                match fnType with
                | TGeneric signature when not typeArgs.IsEmpty ->
                    genericCalls.Value <- (node.Location, signature, typeArgs) :: genericCalls.Value
                | _ -> ()
                match unify fnType' expectedType with
                | Result.Error err ->
                    match mismatchedArgument fnType' argTypes functionCall.Arguments with
                    | Some argument -> Result.Error err |> withLocation argument.Location
                    | None -> Result.Error err
                | Ok unifySubst ->
                    let finalSubst = composeSubst unifySubst argSubst
                    // the return type is whatever returnTypeVar solved to
                    Result.Ok (applySubst finalSubst returnTypeVar, finalSubst)
            | None ->
                // unknown function — can't constrain, return fresh var
                Result.Ok (applySubst argSubst returnTypeVar, argSubst)

    // Let bindings — infer the value's type, that becomes the binding's type
    | LetBindingExpression letBinding ->
        match infer structs env letBinding.Value with
        | Result.Error err -> Result.Error err
        | Ok (valueType, subst) ->
            match unifyAnnotation $"'{letBinding.Name}'" letBinding.Type (applySubst subst valueType) with
            | Result.Error err -> Result.Error err
            | Ok annotationSubst ->
                let subst' = composeSubst annotationSubst subst
                Result.Ok (applySubst subst' valueType, subst')

    // Negation — infer inner, result is same type
    | NegateExpression inner ->
        match infer structs env inner with
        | Result.Error err -> Result.Error err
        | Ok (innerType, subst) ->
            requireClass node.Location SignedNumeric "unary '-'" innerType
            |> Result.map (fun () -> (innerType, subst))

    | UnaryExpression (Not, inner) ->
        match infer structs env inner with
        | Result.Error err -> Result.Error err
        | Ok (innerType, subst) ->
            requireType tBool "'not'" innerType
            |> Result.map (fun boolSubst -> (tBool, composeSubst boolSubst subst))

    | UnaryExpression (BitwiseNot, inner) ->
        match infer structs env inner with
        | Result.Error err -> Result.Error err
        | Ok (innerType, subst) ->
            requireClass node.Location Integer "operator '~~~'" innerType
            |> Result.map (fun () -> (innerType, subst))

    | ConversionExpression (target, inner) ->
        match infer structs env inner, fromTypeDefinition target with
        | Result.Error err, _ -> Result.Error err
        | _, None -> Result.Error { Message = $"cannot convert to {typeName target}"; Expected = tI32; Actual = tI32; Location = None }
        | Ok (innerType, subst), Some targetType ->
            requireClass node.Location (ConvertibleTo target) $"conversion to {typeName target}" innerType
            |> Result.map (fun () -> (targetType, subst))

    | StructConstructExpression construct ->
        inferStructConstruct (infer structs) structs env construct

    | ArrayExpression elements ->
        inferElements (infer structs) env elements
        |> Result.bind (fun (elementType, subst) ->
            requireClass node.Location Sized Intrinsics.arrayOfUnit elementType
            |> Result.map (fun () -> tArray elementType (TSize (int64 elements.Length)), subst))

    | FieldAccessExpression access ->
        match infer structs env access.Target with
        | Result.Error err -> Result.Error err
        | Ok (targetType, subst) -> inferFieldAccess structs targetType subst access.FieldName

    | IfExpression ifExpr ->
        match infer structs env ifExpr.Condition with
        | Result.Error err -> Result.Error err
        | Ok (conditionType, conditionSubst) ->
            match requireType tBool "'then' condition" conditionType |> withLocation ifExpr.Condition.Location with
            | Result.Error err -> Result.Error err
            | Ok boolSubst ->
                let inferBranch (body: ExpressionNode list) (subst: Substitution) =
                    match body with
                    | [] -> Result.Ok (tUnit, subst)
                    | _ ->
                        inferBody structs (env |> Map.map (fun _ t -> applySubst subst t)) body
                        |> Result.map (fun (branchType, branchSubst, _) -> branchType, composeSubst branchSubst subst)
                match inferBranch ifExpr.Then (composeSubst boolSubst conditionSubst) with
                | Result.Error err -> Result.Error err
                | Ok (thenType, thenSubst) ->
                    match inferBranch ifExpr.Else thenSubst with
                    | Result.Error err -> Result.Error err
                    | Ok (elseType, elseSubst) ->
                        let thenType' = applySubst elseSubst thenType
                        let elseType' = applySubst elseSubst elseType
                        match unify thenType' elseType' with
                        | Ok unifySubst ->
                            let subst = composeSubst unifySubst elseSubst
                            Result.Ok (applySubst subst thenType', subst)
                        | Result.Error _ when ifExpr.Else.IsEmpty ->
                            typeError $"'then' without a '|' branch must be unit, got {formatType thenType'}" tUnit thenType'
                        | Result.Error _ ->
                            typeError $"'then' branches must have the same type, got {formatType thenType'} and {formatType elseType'}" thenType' elseType'

    // Function definitions and structs are handled at top level, not here
    | FunctionDefinitionExpression _ -> Result.Ok (freshVar (), emptySubst)
    | StructExpression _ -> Result.Ok (freshVar (), emptySubst)
    | ModuleDeclaration _ -> Result.Ok (freshVar (), emptySubst)
    | LibDeclaration _ -> Result.Ok (freshVar (), emptySubst)
    | OpenDeclaration _ -> Result.Ok (freshVar (), emptySubst)
    | ExternDeclaration _ -> Result.Ok (freshVar (), emptySubst)

/// Infer a sequence of expressions; the last one gives the type. Earlier ones must be unit,
/// let bindings extend the environment, and nested functions are inferred and recorded.
and inferBody (structs: StructEnv) (env: TypeEnv) (body: ExpressionNode list) : Result<InferType * Substitution * TypeEnv, TypeError> =
    let rec loop (exprs: ExpressionNode list) (lastType: InferType) (subst: Substitution) (currentEnv: TypeEnv) =
        let env' = currentEnv |> Map.map (fun _ t -> applySubst subst t)
        match exprs with
        | [] -> Result.Ok (applySubst subst lastType, subst, env')
        | ({ Expr = FunctionDefinitionExpression _ } as first) :: _ ->
            let group, rest = takeRecursiveGroup functionDetailsOf exprs
            let owner = enclosingFunction.Value
            let members = group |> List.choose functionDetailsOf |> List.map (fun details -> $"{owner}${details.Identifier}", details)
            match inferGroup structs env' members |> withLocation first.Location with
            | Result.Error err -> Result.Error err
            | Ok (inferred, groupSubst) ->
                let subst' = composeSubst groupSubst subst
                let envWithFunctions =
                    List.zip members inferred
                    |> List.fold (fun acc ((name, details), (fnType, localEnv)) ->
                        match fnType with
                        | TFun (paramTypes, returnType) ->
                            nestedFunctions.Value <-
                                { Name = name
                                  Parameters = details.Parameters |> List.map (fun p -> let (Word w) = p.Name in w)
                                  ParamTypes = paramTypes
                                  ReturnType = returnType
                                  LocalEnv = localEnv } :: nestedFunctions.Value
                        | _ -> ()
                        Map.add details.Identifier fnType acc) env'
                loop rest (freshVar ()) subst' envWithFunctions
        | ({ Expr = LetBindingExpression letBinding } as expr) :: rest ->
            match infer structs env' expr with
            | Result.Error err -> Result.Error err
            | Ok (valueType, valueSubst) ->
                let subst' = composeSubst valueSubst subst
                let valueType' = applySubst subst' valueType
                boundLets.Value <- (expr.Location, valueType') :: boundLets.Value
                loop rest valueType' subst' (Map.add letBinding.Name valueType' env')
        | expr :: rest ->
            match infer structs env' expr with
            | Result.Error err -> Result.Error err
            | Ok (exprType, exprSubst) ->
                let subst' = composeSubst exprSubst subst
                let exprType' = applySubst subst' exprType
                match rest with
                | [] -> loop rest exprType' subst' env'
                | _ ->
                    match unify exprType' tUnit with
                    | Ok unitSubst -> loop rest tUnit (composeSubst unitSubst subst') env'
                    | Result.Error _ ->
                        typeError $"value is discarded; use `ignore` (expression has type {formatType exprType'})" tUnit exprType' |> withLocation expr.Location
    loop body tI32 emptySubst env

/// Infer a function, or a `let rec ... and ...` group whose members see each other (monomorphically).
/// Members are (lowered name, details); returns each member's type and local environment.
and inferGroup (structs: StructEnv) (env: TypeEnv) (members: (string * FunctionDetails) list)
    : Result<(InferType * TypeEnv) list * Substitution, TypeError> =
    let placeholders =
        members
        |> List.filter (fun (_, details) -> details.Recursion <> NonRecursive)
        |> List.map (fun (_, details) -> details.Identifier, TFun (details.Parameters |> List.map (fun _ -> freshVar ()), freshVar ()))
    let groupEnv = placeholders |> List.fold (fun acc (name, placeholder) -> Map.add name placeholder acc) env
    members
    |> List.fold (fun acc (name, details) ->
        match acc with
        | Result.Error err -> Result.Error err
        | Ok (results, subst) ->
            let env' = groupEnv |> Map.map (fun _ t -> applySubst subst t)
            match inferFunction structs env' name details with
            | Result.Error err -> Result.Error err
            | Ok (fnType, fnSubst, localEnv) ->
                let subst' = composeSubst fnSubst subst
                let recursiveUse =
                    match placeholders |> List.tryFind (fun (n, _) -> n = details.Identifier) with
                    | Some (_, placeholder) -> unify (applySubst subst' placeholder) (applySubst subst' fnType)
                    | None -> Result.Ok emptySubst
                match recursiveUse with
                | Result.Error err ->
                    Result.Error { err with Message = $"recursive use of '{details.Identifier}' does not match its definition: {err.Message}" }
                | Ok placeholderSubst ->
                    Result.Ok (results @ [ fnType, localEnv ], composeSubst placeholderSubst subst')
    ) (Result.Ok ([], emptySubst))
    |> Result.map (fun (results, subst) ->
        results |> List.map (fun (fnType, localEnv) -> applySubst subst fnType, localEnv |> Map.map (fun _ t -> applySubst subst t)),
        subst)

// For `let add x y = x + y`:
//   1. Assign fresh vars: x -> t0, y -> t1
//   2. Infer body: x + y → unify(t0, t1) → both must be same type
//   3. Return type = type of last expression = t0 (which equals t1)
//   4. Function type: (t0, t0) -> t0 (polymorphic — works on any type with +)
and inferFunction (structs: StructEnv) (env: TypeEnv) (loweredName: string) (details: FunctionDetails) : Result<InferType * Substitution * TypeEnv, TypeError> =
    // use explicit type annotation if provided, otherwise fresh var
    let paramTypes = details.Parameters |> List.map (fun param ->
        match fromTypeDefinition param.Type with
        | Some t -> t
        | None -> freshVar ())
    let paramNames = details.Parameters |> List.map (fun param -> let (Word word) = param.Name in word)

    let localEnv =
        List.zip paramNames paramTypes
        |> List.fold (fun acc (name, inferType) -> Map.add name inferType acc) env

    let previousOwner = enclosingFunction.Value
    enclosingFunction.Value <- loweredName
    let (BodyExpression bodyExprs) = details.Body
    let bodyResult = inferBody structs localEnv bodyExprs
    enclosingFunction.Value <- previousOwner

    let annotatedResult =
        bodyResult
        |> Result.bind (fun (returnType, subst, localEnv) ->
            unifyAnnotation $"return type of '{details.Identifier}'" details.Type returnType
            |> Result.map (fun annotationSubst ->
                let subst' = composeSubst annotationSubst subst
                applySubst subst' returnType, subst', localEnv))

    match annotatedResult with
    | Result.Error err -> Result.Error err
    | Ok (returnType, subst, localEnv) ->
        let resolvedParams = paramTypes |> List.map (applySubst subst)
        let fnType = TFun (resolvedParams, returnType)
        let resolvedEnv = localEnv |> Map.map (fun _ t -> applySubst subst t)
        Result.Ok (fnType, subst, resolvedEnv)

// -- Convert between TypeDefinitions and InferType --

/// Convert InferType to TypeDefinitions.
/// Unconstrained type vars default to I32 (language has no generics yet).
/// TFun with params is an error — function types can't be passed as values yet.
/// TFun with no params (zero-arg function) unwraps to the return type.
let rec toTypeDefinition (inferType: InferType) : Result<TypeDefinitions, string> =
    match inferType with
    | TCon name -> Ok (tryPrimitiveType name |> Option.defaultValue (UserDefined name))
    | TApp (TCon RawPtrType, pointee) -> toPointee pointee |> Result.map rawPtrTo
    | TApp (TCon SliceType, element) -> toElement element |> Result.map sliceOf
    | TApp (TApp (TCon ArrayConstructor, element), TSize size) ->
        toTypeDefinition element |> Result.map (fun element -> arrayOf element size)
    | TApp (TApp (TCon ArrayConstructor, _), _) -> Error Intrinsics.arrayWithoutSize
    | TApp _ -> Error $"generic type {inferTypeName inferType} can't be compiled yet (needs monomorphisation, EPICS 8.8)"
    | TVar _ -> Ok I32  // unconstrained → default to i32 (no generics yet)
    | TFun ([], returnType) -> toTypeDefinition returnType
    | TFun _ | TGeneric _ | TSize _ -> Error "function type not representable as a value"

/// ADR-0011.3p §3–4: a pointee is never guessed, and always has a size
and toPointee (inferType: InferType) : Result<TypeDefinitions, string> =
    match inferType with
    | TVar _ -> Error "nothing says what this pointer points to; annotate it, e.g. `RawPtr<u8>`"
    | TCon "unit" -> Error Intrinsics.rawPtrToUnit
    | _ -> toTypeDefinition inferType

and private toElement (inferType: InferType) : Result<TypeDefinitions, string> =
    match inferType with
    | TVar _ -> Error "nothing says what this slice holds; annotate it, e.g. `Slice<u8>`"
    | _ -> toTypeDefinition inferType

and private toArrayElement (inferType: InferType) : Result<TypeDefinitions, string> =
    match inferType with
    | TCon "unit" -> Error Intrinsics.arrayOfUnit
    | _ -> toTypeDefinition inferType

and private toSize (inferType: InferType) : Result<TypeDefinitions, string> =
    match inferType with
    | TSize size -> Ok (Size size)
    | _ -> Error Intrinsics.arrayWithoutSize

/// What a call to `signature` uses for its type parameter `name`; a pointee, slice element or size is never guessed (ADR-0011.3p §3)
and toTypeArgument (signature: GenericSignature) (name: string) (inferType: InferType) : Result<TypeDefinitions, string> =
    let convert =
        signature.ReturnType :: signature.Parameters
        |> List.tryPick (function
            | FixedArray (_, TypeParam size) when size = name -> Some toSize
            | FixedArray (TypeParam element, _) when element = name -> Some toArrayElement
            | Applied (UserDefined SliceType, [ TypeParam element ]) when element = name -> Some toElement
            | _ -> None)
        |> Option.defaultValue toPointee
    convert inferType
