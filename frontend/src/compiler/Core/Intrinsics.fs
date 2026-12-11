/// Functions the compiler provides until the core module declares them (ADR-0016):
/// `Furst.Slice` (ADR-0007.1p §4), `Furst.Unsafe.RawPtr` (ADR-0011 §3, ADR-0011.3p)
module Intrinsics

open Types

/// Opened in every file (ADR-0016 §3)
let coreModule = [ "Furst" ]

/// Only projects flagged `unsafe: true` may use anything in here (ADR-0011.1p)
let unsafeModule = coreModule @ [ "Unsafe" ]

let rawPtrModule = unsafeModule @ [ RawPtrType ]

let sliceModule = coreModule @ [ SliceType ]

type PointerOperation =
  | NullPointer
  | IsNull
  | Offset
  | Read
  | Write
  | Cast
  | SizeOf

let pointerOperations : (string * PointerOperation) list =
  [ "null", NullPointer; "isNull", IsNull; "offset", Offset; "read", Read; "write", Write; "cast", Cast; "sizeOf", SizeOf ]

let private tryOperation (modulePath: string list) (operations: (string * 'operation) list) (fullName: string) =
  operations
  |> List.tryPick (fun (name, operation) ->
    if System.String.Join(".", modulePath @ [ name ]) = fullName then Some operation else None)

let tryPointerOperation (fullName: string) : PointerOperation option = tryOperation rawPtrModule pointerOperations fullName

let pointerSignature (operation: PointerOperation) : GenericSignature =
  let pointee = TypeParam "T"
  let pointer = rawPtrTo pointee
  let signature parameters returnType = { TypeParams = [ "T" ]; Parameters = parameters; ReturnType = returnType }
  match operation with
  | NullPointer -> signature [ Unit ] pointer
  | IsNull -> signature [ pointer ] Bool
  | Offset -> signature [ pointer; I64 ] pointer
  | Read -> signature [ pointer ] pointee
  | Write -> signature [ pointer; pointee ] Unit
  | Cast -> { TypeParams = [ "T"; "U" ]; Parameters = [ pointer ]; ReturnType = rawPtrTo (TypeParam "U") }
  | SizeOf -> signature [ pointer ] U64

type SliceOperation =
  | Length

let sliceOperations : (string * SliceOperation) list = [ "length", Length ]

let trySliceOperation (fullName: string) : SliceOperation option = tryOperation sliceModule sliceOperations fullName

let sliceSignature (operation: SliceOperation) : GenericSignature =
  match operation with
  | Length -> { TypeParams = [ "T" ]; Parameters = [ sliceOf (TypeParam "T") ]; ReturnType = I64 }

/// Whether the operation depends on the pointee's size or layout
let needsLayout (operation: PointerOperation) =
  match operation with
  | Offset | Read | Write | SizeOf -> true
  | NullPointer | IsNull | Cast -> false

/// What a call returns once its type arguments are known
let returnTypeOf (signature: GenericSignature) (typeArgs: TypeDefinitions list) : TypeDefinitions =
  let known = List.zip signature.TypeParams typeArgs |> Map.ofList
  let rec substitute typeDef =
    match typeDef with
    | TypeParam name -> Map.find name known
    | Applied (head, args) -> Applied (substitute head, List.map substitute args)
    | other -> other
  substitute signature.ReturnType

let sliceOfUnit = "`unit` has no size, so `Slice<unit>` can't exist"

let rawPtrToUnit = "`unit` has no size, so `RawPtr<unit>` can't exist; use `RawPtr<u8>` and `RawPtr.cast`"
