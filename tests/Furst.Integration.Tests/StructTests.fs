module Furst.Integration.StructTests

open Xunit
open Furst.Integration.TestHelper

let private pointDecl = """
struct Point {
  x: i32
  y: i32
}
"""

let private run (source: string) =
    let fixture = createProject "structs" "executable" [ "main.fu", source ]
    let result = runProject fixture
    cleanup fixture
    result

let private build (source: string) =
    let fixture = createProject "structs" "executable" [ "main.fu", source ]
    let result = buildProject fixture
    cleanup fixture
    result

let private assertBuildFails (expected: string) (source: string) =
    let result = build source
    Assert.NotEqual(0, result.ExitCode)
    Assert.Contains(expected, result.Stdout + result.Stderr)

[<Fact>]
let ``Field of a constructed struct is the exit code`` () =
    let result = run <| pointDecl + """
let main args =
  let p = Point { x = 40; y = 2 }
  p.x
"""
    Assert.Equal(40, result.ExitCode)

[<Fact>]
let ``Struct passed to a function`` () =
    let result = run <| pointDecl + """
let sum (p: Point) : i32 =
  p.x + p.y

let main args =
  let p = Point { x = 40; y = 2 }
  sum p
"""
    Assert.Equal(42, result.ExitCode)

[<Fact>]
let ``Struct returned from a function`` () =
    let result = run <| pointDecl + """
let make (a: i32) (b: i32) : Point =
  Point {
    x = a
    y = b
  }

let main args =
  let p = make 7 5
  p.x * p.y
"""
    Assert.Equal(35, result.ExitCode)

[<Fact>]
let ``Unannotated parameter is inferred from field access`` () =
    let result = run <| pointDecl + """
let diff p =
  p.x - p.y

let main args =
  diff (Point { x = 50; y = 8 })
"""
    Assert.Equal(42, result.ExitCode)

[<Fact>]
let ``Nested struct with chained field access`` () =
    let result = run <| pointDecl + """
struct Segment {
  start: Point
  finish: Point
}

let length (s: Segment) =
  s.finish.x - s.start.x

let main args =
  let s = Segment {
    start = Point { x = 3; y = 4 }
    finish = Point { x = 20; y = 6 }
  }
  length s + s.finish.y + s.start.y
"""
    Assert.Equal(27, result.ExitCode)

[<Fact>]
let ``Struct alongside a qualified cross-file call`` () =
    let fixture = createProject "structsmulti" "executable" [
        "math.fu", """
let add x y =
  x + y
"""
        "main.fu", pointDecl + """
let main args =
  let p = Point { x = 20; y = 22 }
  Math.add p.x p.y
"""
    ]
    let result = runProject fixture
    cleanup fixture
    Assert.Equal(42, result.ExitCode)

[<Fact>]
let ``Field type mismatch fails build`` () =
    pointDecl + """
let main args =
  let p = Point { x = 1.5; y = 2 }
  p.y
"""
    |> assertBuildFails "field 'x' of 'Main.Point' expects i32"

[<Fact>]
let ``Missing field fails build`` () =
    pointDecl + """
let main args =
  let p = Point { x = 1 }
  p.x
"""
    |> assertBuildFails "missing field(s) 'y'"

[<Fact>]
let ``Extra field fails build`` () =
    pointDecl + """
let main args =
  let p = Point { x = 1; y = 2; z = 3 }
  p.x
"""
    |> assertBuildFails "has no field 'z'"

[<Fact>]
let ``Duplicate field fails build`` () =
    pointDecl + """
let main args =
  let p = Point { x = 1; x = 2; y = 3 }
  p.x
"""
    |> assertBuildFails "field 'x' is given more than once"

[<Fact>]
let ``Unknown type annotation fails build`` () =
    """
let first (p: Pair) =
  1

let main args =
  0
"""
    |> assertBuildFails "unknown type 'Pair'"

[<Fact>]
let ``Struct declared in another file is constructed and read`` () =
    let fixture = createProject "structs" "executable" [
        "geo.fu", """
struct Point {
  x: i64
  y: i64
}

let at (v: i64) =
  Point { x = v; y = v + v }
"""
        "main.fu", """
open Geo

let main args =
  let p = at (i64 20)
  let q = Point { x = p.x; y = i64 2 }
  i32 (q.x + q.y)
"""
    ]
    let result = runProject fixture
    cleanup fixture
    Assert.True((result.ExitCode = 22), $"exit {result.ExitCode}: {result.Stdout}{result.Stderr}")

[<Fact>]
let ``Fields of parenthesised call results`` () =
    let result = run <| pointDecl + """
struct Line {
  start: Point
  finish: Point
}

let make a b =
  Point { x = a; y = b }

let line a =
  Line { start = make a 2; finish = make 30 40 }

let add a b =
  a + b

let main args =
  add (make 1 2).y (line 0).finish.y
"""
    Assert.Equal(42, result.ExitCode)
