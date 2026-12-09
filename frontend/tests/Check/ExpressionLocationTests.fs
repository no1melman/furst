module Furst.Tests.Check.ExpressionLocationTests

open Xunit
open Furst.Tests.CompileHelper

let private typeError (source: string) =
    match compileSource [ "main.fu", source ] with
    | Ok _ -> failwith "expected a type error"
    | Error e -> e

[<Fact>]
let ``Operator mismatch points at the operation`` () =
    let e = typeError "let f (a: i32) (b: bool) =\n  let x = 1\n  x + (a + b)\n"
    Assert.Contains("needs both operands of the same type", e)
    Assert.Contains("at line 3, column 7", e)

[<Fact>]
let ``Discarded value points at the discarded expression`` () =
    let e = typeError "let f (a: i32) =\n  let x = 1\n  a + 1\n  x\n"
    Assert.Contains("value is discarded", e)
    Assert.Contains("at line 3, column 3", e)

[<Fact>]
let ``Struct field mismatch points at the field value`` () =
    let e = typeError "struct Pt {\n  x: i32\n}\n\nlet f (a: bool) =\n  Pt { x = a }\n"
    Assert.Contains("field 'x' of 'Main.Pt' expects i32, got bool", e)
    Assert.Contains("at line 6, column 12", e)

[<Fact>]
let ``Wrong argument type points at the argument`` () =
    let e = typeError "let g (a: i32) (b: i32) =\n  a + b\n\nlet f (c: bool) =\n  g 1 c\n"
    Assert.Contains("at line 5, column 7", e)

[<Fact>]
let ``then condition error points at the condition`` () =
    let e = typeError "let f (a: i32) =\n  a then 1 | 2\n"
    Assert.Contains("'then' condition needs bool", e)
    Assert.Contains("at line 2, column 3", e)

[<Fact>]
let ``Error in a nested function points inside it`` () =
    let e = typeError "let f (a: i32) =\n  let inner (b: bool) =\n    b + 1\n  inner true\n"
    Assert.Contains("at line 3, column 5", e)

[<Fact>]
let ``Deferred operand constraint points at the operation`` () =
    let e = typeError "let add x y =\n  x + y\n\nlet main args =\n  let r = add true false\n  0\n"
    Assert.Contains("needs a numeric type, got bool", e)
    Assert.Contains("at line 2, column 3", e)

[<Fact>]
let ``Forward reference points at the reference`` () =
    let e = typeError "let f a =\n  let x = a\n  g x\n\nlet g b =\n  b\n"
    Assert.Contains("forward reference to undeclared symbol 'g'", e)
    Assert.Contains("at line 3, column 3", e)
