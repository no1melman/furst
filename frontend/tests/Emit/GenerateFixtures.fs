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

let private lowerWithPath (modPath: string list) (source: string) =
    let fileName = "test.fu"
    match Lexer.tokenise fileName source with
    | Error e -> failwith $"Parse error: {e}"
    | Ok rows ->
        let nodes =
            match RowParser.parseFile rows emptyState with
            | Error e -> failwith $"AST error: {e.Message}"
            | Ok (nodes, _) -> nodes
        let ctx: Types.CompileContext = { ProjectType = Types.Executable; EntryPoint = Some Pipeline.EntryPointName; ModulePath = Types.ModulePath modPath }
        match Pipeline.lower ctx nodes with
        | Ok defs -> defs
        | Error e -> failwith $"Type error: {e}"

let private lower (source: string) = lowerWithPath [] source

let private writeFixture (name: string) (source: string) =
    Directory.CreateDirectory(fixtureDir) |> ignore
    let outputPath = Path.Combine(fixtureDir, name + ".fso")
    let defs = lower source
    FsoWriter.writeFso outputPath (name + ".fu") defs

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

let main n =
  compute n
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
    FsoWriter.writeFso outputPath (name + ".fu") defs

[<Fact>]
let ``Generate fixture: module_path`` () =
    writeFixtureWithPath "module_path" ["Math"] """
let add x y =
  x + y

private let helper x =
  x + 1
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
