module Furst.Integration.TopLevelValueTests

open Xunit
open Furst.Integration.TestHelper

let private runFiles (sources: (string * string) list) =
    let fixture = createProject "toplevel" "executable" sources
    let result = runProject fixture
    cleanup fixture
    result

let private run (source: string) = runFiles [ "main.fu", source ]

[<Fact>]
let ``Top-level constant is the exit code`` () =
    let result = run """
let answer = 42

let main args =
  answer
"""
    Assert.Equal(42, result.ExitCode)

[<Fact>]
let ``Top-level constant built from another constant`` () =
    let result = run """
let base = 40

let answer = base + 2

let main args =
  answer
"""
    Assert.Equal(42, result.ExitCode)

[<Fact>]
let ``Top-level struct constant bound to a local`` () =
    let result = run """
struct Point {
  x: i32
  y: i32
}

let origin = Point { x = 40; y = 2 }

let main args =
  let p = origin
  p.x + p.y
"""
    Assert.Equal(42, result.ExitCode)

[<Fact>]
let ``Constant from another module by qualified name`` () =
    let result = runFiles [
        "consts.fu", """
mod Consts

let answer = 42
"""
        "main.fu", """
let main args =
  Consts.answer
"""
    ]
    Assert.Equal(42, result.ExitCode)

[<Fact>]
let ``Constant from an opened module by short name`` () =
    let result = runFiles [
        "consts.fu", """
mod Consts

let answer = 42
"""
        "main.fu", """
open Consts

let main args =
  answer
"""
    ]
    Assert.Equal(42, result.ExitCode)

let private pointDecl = """
struct Point {
  x: i32
  y: i32
}
"""

[<Fact>]
let ``Field access on a top-level struct constant`` () =
    let result = run <| pointDecl + """
let origin = Point { x = 40; y = 2 }

let main args =
  origin.x + origin.y
"""
    Assert.Equal(42, result.ExitCode)

[<Fact>]
let ``Chained field access on a top-level struct constant`` () =
    let result = run <| pointDecl + """
struct Segment {
  start: Point
  finish: Point
}

let seg = Segment { start = Point { x = 40; y = 0 }; finish = Point { x = 0; y = 2 } }

let main args =
  seg.start.x + seg.finish.y
"""
    Assert.Equal(42, result.ExitCode)

[<Fact>]
let ``Field access on a constant from another module, qualified and opened`` () =
    let geometry = "mod Geometry\n" + pointDecl + """
let origin = Point { x = 40; y = 2 }
"""
    let result = runFiles [
        "geometry.fu", geometry
        "main.fu", """
open Geometry

let main args =
  Geometry.origin.x + origin.y
"""
    ]
    Assert.Equal(42, result.ExitCode)
