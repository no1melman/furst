module Furst.Tests.Compile.CrossFileInferenceTests

open Xunit
open Types
open Lowered
open Furst.Tests.CompileHelper

let private findFunction name defs =
    defs |> List.pick (function TopFunction fn when fn.Name = name -> Some fn | _ -> None)

let private compiled result =
    match result with
    | Ok defs -> defs
    | Error e -> failwith $"Expected success, got: {e}"

let private wideMath = """
let wide (x: i64) =
  x + x
"""

[<Fact>]
let ``Qualified call takes its types from the other file`` () =
    let defs = compiled (compileSource [ "math.fu", wideMath; "main.fu", """
let g x =
  Math.wide x
""" ])
    let fn = findFunction "g" defs
    Assert.Equal(I64, fn.Parameters.Head.Type)
    Assert.Equal(I64, fn.ReturnType)

[<Fact>]
let ``Call through an open takes its types from the other file`` () =
    let defs = compiled (compileSource [ "math.fu", wideMath; "main.fu", """
open Math

let g x =
  wide x
""" ])
    Assert.Equal(I64, (findFunction "g" defs).ReturnType)

[<Fact>]
let ``Argument of the wrong width is a type error at the call site`` () =
    match compileSource [ "math.fu", wideMath; "main.fu", """
let g () =
  Math.wide 21
""" ] with
    | Ok _ -> Assert.Fail("Expected a type error")
    | Error e ->
        Assert.Contains("main.fu", e)
        Assert.Contains("expected i64, got i32", e)

[<Fact>]
let ``Wrong argument type for another file's function is a type error`` () =
    match compileSource [ "math.fu", wideMath; "main.fu", """
let g () =
  Math.wide true
""" ] with
    | Ok _ -> Assert.Fail("Expected a type error")
    | Error e -> Assert.Contains("bool", e)

[<Fact>]
let ``Function from an earlier module group in the same file keeps its types`` () =
    let defs = compiled (compileSource [ "main.fu", """
mod Math
  let wide (x: i64) =
    x + x

let g x =
  Math.wide x
""" ])
    Assert.Equal(I64, (findFunction "g" defs).ReturnType)

[<Fact>]
let ``Manifest signature types the call`` () =
    let defs = compiled (compileWithManifest [| "Dep.Helpers.wide 1 i64 i64" |] [ "main.fu", """
let g x =
  Dep.Helpers.wide x
""" ])
    let fn = findFunction "g" defs
    Assert.Equal(I64, fn.Parameters.Head.Type)
    Assert.Equal(I64, fn.ReturnType)

[<Fact>]
let ``Untyped manifest lines still resolve`` () =
    compiled (compileWithManifest [| "Dep.Helpers.greet 1" |] [ "main.fu", """
let g x =
  Dep.Helpers.greet x
""" ]) |> ignore

[<Fact>]
let ``Struct from another file is visible`` () =
    let defs = compiled (compileSource [ "geo.fu", """
struct Point {
  x: i64
  y: i64
}
"""
                                         "main.fu", """
open Geo

let getX (p: Point) =
  p.x
""" ])
    let fn = findFunction "getX" defs
    Assert.Equal(UserDefined "Geo.Point", fn.Parameters.Head.Type)
    Assert.Equal(I64, fn.ReturnType)

[<Fact>]
let ``Field access on another file's function result uses its struct`` () =
    let defs = compiled (compileSource [ "geo.fu", """
struct Point {
  x: i64
  y: i64
}

let at (v: i64) =
  Point { x = v; y = v }
"""
                                         "main.fu", """
let g () =
  let p = Geo.at (i64 7)
  p.y
""" ])
    Assert.Equal(I64, (findFunction "g" defs).ReturnType)
