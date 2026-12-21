/// Functions the compiler provides until the core module declares them (ADR-0016):
/// `Furst.Slice` (ADR-0007.1p §4, ADR-0007.5p §6–7), `Furst.Array` (ADR-0007.5p §2), `Furst.Unsafe.RawPtr` (ADR-0011 §3, ADR-0011.3p)
module Intrinsics

open Types

/// Opened in every file (ADR-0016 §3)
let coreModule = [ "Furst" ]

/// Only projects flagged `unsafe: true` may use anything in here (ADR-0011.1p)
let unsafeModule = coreModule @ [ "Unsafe" ]

let rawPtrModule = unsafeModule @ [ RawPtrType ]

let sliceModule = coreModule @ [ SliceType ]

let arrayModule = coreModule @ [ "Array" ]

type PointerOperation =
  | NullPointer
  | IsNull
  | Offset
  | Read
  | Write
  | Cast
  | SizeOf

let pointerOperations : (string list * PointerOperation) list =
  [ "null", NullPointer; "isNull", IsNull; "offset", Offset; "read", Read; "write", Write; "cast", Cast; "sizeOf", SizeOf ]
  |> List.map (fun (name, operation) -> rawPtrModule @ [ name ], operation)

let private tryOperation (operations: (string list * 'operation) list) (fullName: string) =
  operations
  |> List.tryPick (fun (path, operation) -> if System.String.Join(".", path) = fullName then Some operation else None)

let tryPointerOperation (fullName: string) : PointerOperation option = tryOperation pointerOperations fullName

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
  | Pointer
  | ItemOr
  | OfArray
  | Clamp

/// `ptr` hands out a raw pointer, so it lives in `Furst.Unsafe` (ADR-0007.1p §3)
let sliceOperations : (string list * SliceOperation) list =
  [ sliceModule @ [ "length" ], Length
    unsafeModule @ [ "ptr" ], Pointer
    sliceModule @ [ "itemOr" ], ItemOr
    sliceModule @ [ "ofArray" ], OfArray
    sliceModule @ [ "clamp" ], Clamp ]

let trySliceOperation (fullName: string) : SliceOperation option = tryOperation sliceOperations fullName

let sliceSignature (operation: SliceOperation) : GenericSignature =
  let element = TypeParam "T"
  let slice = sliceOf element
  let signature parameters returnType = { TypeParams = [ "T" ]; Parameters = parameters; ReturnType = returnType }
  match operation with
  | Length -> signature [ slice ] I64
  | Pointer -> signature [ slice ] (rawPtrTo element)
  | ItemOr -> signature [ element; I64; slice ] element
  | OfArray -> { TypeParams = [ "T"; "N" ]; Parameters = [ FixedArray (element, TypeParam "N") ]; ReturnType = slice }
  | Clamp -> signature [ I64; I64; slice ] slice

type ArrayOperation =
  | Fill

let arrayOperations : (string list * ArrayOperation) list =
  [ arrayModule @ [ "fill" ], Fill ]

let tryArrayOperation (fullName: string) : ArrayOperation option = tryOperation arrayOperations fullName

let arraySignature (operation: ArrayOperation) : GenericSignature =
  let element = TypeParam "T"
  match operation with
  | Fill -> { TypeParams = [ "T"; "N" ]; Parameters = [ element ]; ReturnType = FixedArray (element, TypeParam "N") }

/// Whether the operation depends on the pointee's size or layout
let needsLayout (operation: PointerOperation) =
  match operation with
  | Offset | Read | Write | SizeOf -> true
  | NullPointer | IsNull | Cast -> false

let trySignature (fullName: string) : GenericSignature option =
  tryPointerOperation fullName
  |> Option.map pointerSignature
  |> Option.orElseWith (fun () -> trySliceOperation fullName |> Option.map sliceSignature)
  |> Option.orElseWith (fun () -> tryArrayOperation fullName |> Option.map arraySignature)

/// What a call takes and returns once its type arguments are known
let instantiate (signature: GenericSignature) (typeArgs: TypeDefinitions list) : TypeDefinitions list * TypeDefinitions =
  let known = List.zip signature.TypeParams typeArgs |> Map.ofList
  let rec substitute typeDef =
    match typeDef with
    | TypeParam name -> Map.find name known
    | Applied (head, args) -> Applied (substitute head, List.map substitute args)
    | FixedArray (element, size) -> FixedArray (substitute element, substitute size)
    | other -> other
  List.map substitute signature.Parameters, substitute signature.ReturnType

let returnTypeOf (signature: GenericSignature) (typeArgs: TypeDefinitions list) : TypeDefinitions =
  instantiate signature typeArgs |> snd

let sliceOfUnit = "`unit` has no size, so `Slice<unit>` can't exist"

let arrayOfUnit = "`unit` has no size, so an array can't hold it"

let arrayWithoutSize = "nothing says how long this array is; annotate it, e.g. `u8[4096]`"

let rawPtrToUnit = "`unit` has no size, so `RawPtr<unit>` can't exist; use `RawPtr<u8>` and `RawPtr.cast`"
