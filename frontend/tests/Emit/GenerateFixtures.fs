module Furst.Tests.GenerateFixtures

open System.IO
open Xunit
open Types
open Ast
open RowParser
open TokenCombinators
open Lowered

let private fixtureDir =
    Path.Combine(__SOURCE_DIRECTORY__, "..", "..", "..", "backend", "tests", "fixtures")

let private lowerKnowing (known: Pipeline.Known) (ctx: Types.CompileContext) (source: string) =
    let fileName = "test.fu"
    match Lexer.tokenise fileName source with
    | Error e -> failwith $"Parse error: {e}"
    | Ok rows ->
        let nodes =
            match RowParser.parseFile rows emptyState with
            | Error e -> failwith $"AST error: {e.Message}"
            | Ok (nodes, _) -> nodes
        match Pipeline.lowerWith known ctx nodes with
        | Ok defs -> defs
        | Error e -> failwith $"Type error: {e}"

let private lowerInContext = lowerKnowing Pipeline.noneKnown

let private lowerWithPath (modPath: string list) (source: string) =
    lowerInContext { ProjectType = Types.Executable; EntryPoint = Some Pipeline.EntryPointName; ModulePath = Types.ModulePath modPath } source

let private lower (source: string) = lowerWithPath [] source

let private writeDefs (name: string) (defs: TopLevelDef list) =
    Directory.CreateDirectory(fixtureDir) |> ignore
    FsoWriter.writeFso (Path.Combine(fixtureDir, name + ".fso")) (name + ".fu") Map.empty defs

let private writeFixture (name: string) (source: string) = lower source |> writeDefs name

/// The built-ins are known by their full names only
let private writeBuiltinFixture (name: string) (source: string) =
    let ctx: Types.CompileContext = { ProjectType = Types.Executable; EntryPoint = Some Pipeline.EntryPointName; ModulePath = Types.ModulePath [] }
    lowerKnowing { Pipeline.noneKnown with Functions = Pipeline.intrinsics } ctx source |> writeDefs name

[<Fact>]
let ``Generate fixture: simple_add`` () =
    writeFixture "simple_add" """
let add x y =
  x + y
"""

[<Fact>]
let ``Generate fixture: literal_int`` () =
    writeFixture "literal_int" """
let x = 42
"""

[<Fact>]
let ``Generate fixture: nested_function`` () =
    writeFixture "nested_function" """
let outer x =
  let inner y =
    y
  inner 5
"""

[<Fact>]
let ``Generate fixture: captured_param`` () =
    writeFixture "captured_param" """
let outer x =
  let inner y =
    x + y
  inner 5
"""

[<Fact>]
let ``Generate fixture: multi_function`` () =
    writeFixture "multi_function" """
let foo a =
  a

let bar b =
  b
"""

[<Fact>]
let ``Generate fixture: chained_ops`` () =
    writeFixture "chained_ops" """
let f a b c =
  a + b + c
"""

[<Fact>]
let ``Generate fixture: let_binding`` () =
    writeFixture "let_binding" """
let f x =
  let y = x + 1
  y
"""

[<Fact>]
let ``Generate fixture: return_42`` () =
    writeFixture "return_42" """
let main args =
  42
"""

[<Fact>]
let ``Generate fixture: add_and_return`` () =
    writeFixture "add_and_return" """
let add x y =
  x + y

let main args =
  add 13 29
"""

[<Fact>]
let ``Generate fixture: big_script`` () =
    writeFixture "big_script" """
let compute a =
  let step1 x =
    x + 1
  let step2 y =
    y + 2
  step1 a

let main args =
  compute 7
"""

[<Fact>]
let ``Generate fixture: float_add`` () =
    writeFixture "float_add" """
let addFloats x y =
  x + y

let main args =
  let r = addFloats 1.5 2.5
  0
"""

let private writeFixtureWithPath (name: string) (modPath: string list) (source: string) =
    Directory.CreateDirectory(fixtureDir) |> ignore
    let outputPath = Path.Combine(fixtureDir, name + ".fso")
    let defs = lowerWithPath modPath source
    FsoWriter.writeFso outputPath (name + ".fu") Map.empty defs

[<Fact>]
let ``Generate fixture: module_path`` () =
    writeFixtureWithPath "module_path" ["Math"] """
let add x y =
  x + y

private let helper x =
  x + 1
"""

[<Fact>]
let ``Generate fixture: bool_literal`` () =
    writeFixture "bool_literal" """
let yes =
  true

let no =
  false
"""

[<Fact>]
let ``Generate fixture: compare_ops`` () =
    writeFixture "compare_ops" """
let lessSigned (a: i32) (b: i32) =
  a < b

let lessUnsigned (a: u32) (b: u32) =
  a < b

let lessFloat (a: double) (b: double) =
  a < b

let atLeastByte (a: u8) (b: u8) =
  a >= b

let same (a: i64) (b: i64) =
  a = b

let differ (a: char) (b: char) =
  a <> b
"""

[<Fact>]
let ``Generate fixture: logical_ops`` () =
    writeFixture "logical_ops" """
let both (a: bool) (b: bool) =
  a && b

let either (a: bool) (b: bool) =
  a || b

let negate (a: bool) =
  not a
"""

[<Fact>]
let ``Generate fixture: div_ops`` () =
    writeFixture "div_ops" """
let divSigned (a: i32) (b: i32) =
  a / b

let remSigned (a: i64) (b: i64) =
  a % b

let divUnsigned (a: u16) (b: u16) =
  a / b

let remUnsigned (a: u64) (b: u64) =
  a % b

let divFloat (a: double) (b: double) =
  a / b
"""

[<Fact>]
let ``Generate fixture: int_widths`` () =
    writeFixture "int_widths" """
let byte =
  200uy

let signedByte =
  -128y

let short =
  -300s

let ushort =
  65535us

let word =
  4000000000u

let long =
  9000000000L

let ulong =
  18446744073709551615UL

let single =
  1.5f

let hex =
  0xFFFF_FFFF

let bin =
  0b1010_0101uy
"""

[<Fact>]
let ``Generate fixture: bitwise_ops`` () =
    writeFixture "bitwise_ops" """
let mask (a: u8) (b: u8) =
  a &&& b

let combine (a: i32) (b: i32) =
  a ||| b

let flip (a: i16) (b: i16) =
  a ^^^ b

let invert (a: u32) =
  ~~~a

let shiftLeft (a: u8) (n: u8) =
  a <<< n

let shiftUnsigned (a: u8) (n: u8) =
  a >>> n

let shiftSigned (a: i8) (n: i8) =
  a >>> n
"""

[<Fact>]
let ``Generate fixture: conversions`` () =
    writeFixture "conversions" """
let narrow (a: i32) =
  u8 a

let widenSigned (a: i8) =
  i64 a

let widenUnsigned (a: u8) =
  i64 a

let toDouble (a: i32) =
  double a

let unsignedToFloat (a: u32) =
  float a

let toSigned (a: double) =
  i32 a

let toUnsigned (a: double) =
  u16 a

let widenFloat (a: float) =
  double a

let fromBool (a: bool) =
  i32 a

let fromChar (a: char) =
  u8 a

let toChar (a: i32) =
  char a
"""

[<Fact>]
let ``Generate fixture: char_literal`` () =
    writeFixture "char_literal" """
let letter =
  'a'

let emoji =
  '\u{1F600}'

let newline =
  '\n'
"""

[<Fact>]
let ``Generate fixture: core_expr_run`` () =
    writeFixture "core_expr_run" """
let isSmall (x: u8) =
  x < 10uy

let main args =
  let mask = (0xFFuy >>> 4uy) &&& 0x0Fuy
  let ok = isSmall 5uy && not (isSmall 200uy) || 1 / 0 = 3
  i32 mask + i32 ok + i32 (85u / 2u) + i32 (-7 % 3) + i32 (i8 200.0)
"""

[<Fact>]
let ``Generate fixture: div_by_zero`` () =
    writeFixture "div_by_zero" """
let div a b =
  a / b

let main args =
  div 7 0
"""

[<Fact>]
let ``Generate fixture: struct_basic`` () =
    writeFixture "struct_basic" """
struct Point {
  x: i32
  y: i32
}

let make (a: i32) (b: i32) : Point =
  Point { x = a; y = b }

let sum (p: Point) =
  p.x + p.y

let main args =
  let p = make 20 22
  sum p
"""

[<Fact>]
let ``Generate fixture: struct_nested`` () =
    writeFixture "struct_nested" """
struct Point {
  x: i32
  y: i32
}

struct Segment {
  start: Point
  finish: Point
}

let main args =
  let s = Segment {
    start = Point { x = 1; y = 2 }
    finish = Point {
      x = 30
      y = 9
    }
  }
  s.start.y + s.finish.x + s.finish.y
"""

[<Fact>]
let ``Generate fixture: struct_module`` () =
    writeFixtureWithPath "struct_module" ["Geo"] """
struct Point {
  x: i32
  y: i32
}

let origin (n: i32) =
  Point { x = n; y = n }

let getY (p: Point) =
  p.y
"""

[<Fact>]
let ``Generate fixture: if_else`` () =
    writeFixture "if_else" """
let pick (c: bool) (a: i32) (b: i32) =
  let r = c then a | b
  r

let choose (c: bool) =
  c then 1 | 2
"""

[<Fact>]
let ``Generate fixture: tail_loop`` () =
    writeFixture "tail_loop" """
let rec sumTo (acc: i32) (n: i32) =
  let next = acc + n
  n = 0 then acc | sumTo next (n - 1)
"""

[<Fact>]
let ``Generate fixture: mutual_recursion`` () =
    writeFixture "mutual_recursion" """
let rec isEven (n: i32) = n = 0 then true | isOdd (n - 1)
and isOdd (n: i32) = n = 0 then false | isEven (n - 1)
"""

[<Fact>]
let ``Generate fixture: unit_function`` () =
    writeFixture "unit_function" """
let noop (x: i32) =
  ()

let twice (x: i32) =
  noop x
  noop x

let main args =
  twice 1
  ignore 5
  0
"""

[<Fact>]
let ``Generate fixture: extern_call`` () =
    writeFixture "extern_call" """
extern "abs" distance (n: i32) : i32
extern getpid () : i32
extern exit (code: i32) : unit

let main args =
  getpid () > 0 then exit (distance (0 - 42))
  0
"""

[<Fact>]
let ``Generate fixture: extern_narrow`` () =
    writeFixture "extern_narrow" """
extern narrow (a: i8) (b: u16) (c: bool) (d: i32) : bool

let call (a: i8) = narrow a 2us true 3
"""

[<Fact>]
let ``Generate fixture: library_main`` () =
    Directory.CreateDirectory(fixtureDir) |> ignore
    let ctx: Types.CompileContext = { ProjectType = Types.Library; EntryPoint = None; ModulePath = Types.ModulePath [ "Lib" ] }
    let defs = lowerInContext ctx """
let main (x: i32) =
  x + 1

let run (x: i32) =
  Lib.main x
"""
    FsoWriter.writeFso (Path.Combine(fixtureDir, "library_main.fso")) "library_main.fu" Map.empty defs

[<Fact>]
let ``Generate fixture: executable_main`` () =
    Directory.CreateDirectory(fixtureDir) |> ignore
    let defs = lowerWithPath [ "App" ] "let main args = 0\n"
    FsoWriter.writeFso (Path.Combine(fixtureDir, "executable_main.fso")) "executable_main.fu" Map.empty defs

[<Fact>]
let ``Generate fixture: raw_pointer`` () =
    Directory.CreateDirectory(fixtureDir) |> ignore
    let ctx: Types.CompileContext = { ProjectType = Types.Executable; EntryPoint = Some Pipeline.EntryPointName; ModulePath = Types.ModulePath [] }
    let known = { Pipeline.noneKnown with Functions = Pipeline.intrinsics }
    let defs = lowerKnowing known ctx """
struct Pair {
  small: i32
  big: i64
}

extern malloc (size: u64) : RawPtr<u8>

let pairSize (p: RawPtr<Pair>) = Furst.Unsafe.RawPtr.sizeOf p

let store (p: RawPtr<Pair>) = Furst.Unsafe.RawPtr.write (Furst.Unsafe.RawPtr.offset p 1L) (Pair { small = 1; big = 26L })

let load (p: RawPtr<Pair>) = (Furst.Unsafe.RawPtr.read (Furst.Unsafe.RawPtr.offset p 1L)).big

let none () : RawPtr<u8> = Furst.Unsafe.RawPtr.null ()

let main args =
  let p : RawPtr<Pair> = Furst.Unsafe.RawPtr.cast (malloc 32UL)
  store p
  Furst.Unsafe.RawPtr.isNull (none ()) then i32 (load p) + i32 (pairSize p) | 1
"""
    FsoWriter.writeFso (Path.Combine(fixtureDir, "raw_pointer.fso")) "raw_pointer.fu" Map.empty defs

[<Fact>]
let ``Generate fixture: byte_string`` () =
    writeFixture "byte_string" """
let greeting () = b"hi\n"

let again () = b"hi\n"

let empty () = b""

let pass (s: Slice<u8>) = s

let kept () =
  let s = b"ok"
  pass s
"""

[<Fact>]
let ``Generate fixture: arrays`` () =
    writeFixture "arrays" """
struct Row {
  cells: i32[2]
}

let build n = [n; n + 1; 3]

let pass (xs: i32[3]) = xs

let rows () = [[1uy; 2uy]; [3uy; 4uy]; [5uy; 6uy]]

let kept () =
  let row = Row { cells = [7; 8] }
  row.cells
"""

[<Fact>]
let ``Generate fixture: slice_operations`` () =
    writeBuiltinFixture "slice_operations" """
let count (s: Slice<u8>) = Furst.Slice.length s

let first (s: Slice<u8>) = Furst.Unsafe.RawPtr.read (Furst.Unsafe.ptr s)

let third (s: Slice<u8>) = Furst.Slice.itemOr 0uy 2L s

let part (a: i64) (b: i64) (s: Slice<i32>) = Furst.Slice.clamp a b s

let main args = i32 (count b"hello")
"""

[<Fact>]
let ``Generate fixture: array_fill`` () =
    writeBuiltinFixture "array_fill" """
let filled (n: u8) : u8[4096] = Furst.Array.fill n

let grid () : i32[2][3] = Furst.Array.fill (Furst.Array.fill 7)

let seven () = 7

let sevens () : i32[4] = Furst.Array.fill (seven ())
"""

[<Fact>]
let ``Generate fixture: slice_of_array`` () =
    writeBuiltinFixture "slice_of_array" """
struct Row {
  id: i32
  cells: i32[2]
}

let count (s: Slice<i32>) = Furst.Slice.length s

let named (n: i32) =
  let xs = [n; 2]
  Furst.Slice.itemOr 0 1L (Furst.Slice.ofArray xs)

let parameter (xs: i32[3]) =
  let a = Furst.Slice.ofArray xs
  let b = Furst.Slice.ofArray xs
  Furst.Slice.itemOr 0 0L a + Furst.Slice.itemOr 0 1L b

let field (n: i32) =
  let row = Row { id = n; cells = [n; 2] }
  Furst.Slice.itemOr 0 1L (Furst.Slice.ofArray row.cells)

let shared () = count (Furst.Slice.ofArray [1; 2])

let untouched (s: Slice<i32>) = count s

let rec rounds (xs: i32[2]) (n: i32) : i32 =
  n = 0 then Furst.Slice.itemOr 0 0L (Furst.Slice.ofArray xs)
  | rounds [n; n] (n - 1)
"""
