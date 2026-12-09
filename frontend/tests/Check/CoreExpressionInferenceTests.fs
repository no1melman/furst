module Furst.Tests.Check.CoreExpressionInferenceTests

open Xunit
open Types
open Lowered
open Furst.Tests.CompileHelper

let private compile (source: string) = compileSource [ "main.fu", source ]

let private functionNamed (name: string) (defs: TopLevelDef list) =
    defs |> List.pick (function
        | TopFunction fn when fn.Name = name -> Some fn
        | _ -> None)

let private returnTypeOf (name: string) (source: string) =
    match compile source with
    | Ok defs -> (functionNamed name defs).ReturnType
    | Error e -> failwith $"should compile: {e}"

let private typeError (source: string) =
    match compile source with
    | Ok _ -> failwith "expected a type error"
    | Error e -> e

[<Fact>]
let ``Bool literal has type bool`` () =
    Assert.Equal(Bool, returnTypeOf "f" "let f =\n  true\n")

[<Fact>]
let ``Comparison gives bool`` () =
    Assert.Equal(Bool, returnTypeOf "f" "let f (a: u8) (b: u8) =\n  a <= b\n")

[<Fact>]
let ``Comparison of unannotated params defaults operands to i32`` () =
    match compile "let f a b =\n  a < b\n" with
    | Ok defs ->
        let fn = functionNamed "f" defs
        Assert.Equal(Bool, fn.ReturnType)
        Assert.Equal<TypeDefinitions list>([ I32; I32 ], fn.Parameters |> List.map _.Type)
    | Error e -> Assert.Fail(e)

[<Fact>]
let ``Logical operators infer bool parameters`` () =
    match compile "let f a b =\n  not a && b\n" with
    | Ok defs ->
        let fn = functionNamed "f" defs
        Assert.Equal(Bool, fn.ReturnType)
        Assert.Equal<TypeDefinitions list>([ Bool; Bool ], fn.Parameters |> List.map _.Type)
    | Error e -> Assert.Fail(e)

[<Fact>]
let ``Sized literal types flow into functions`` () =
    Assert.Equal(U8, returnTypeOf "f" "let f x =\n  x &&& 0x0Fuy\n")
    Assert.Equal(I64, returnTypeOf "g" "let g x =\n  x / 2L\n")
    Assert.Equal(Float, returnTypeOf "h" "let h x =\n  x * 2.0f\n")
    Assert.Equal(Char, returnTypeOf "c" "let c =\n  'a'\n")

[<Fact>]
let ``Conversion gives the target type`` () =
    Assert.Equal(U8, returnTypeOf "f" "let f (x: i32) =\n  u8 x\n")
    Assert.Equal(Double, returnTypeOf "g" "let g (x: u64) =\n  double x\n")
    Assert.Equal(I32, returnTypeOf "h" "let h (x: bool) =\n  i32 x\n")
    Assert.Equal(Char, returnTypeOf "k" "let k (x: i32) =\n  char x\n")

[<Fact>]
let ``Mixed operand types are an error`` () =
    let e = typeError "let f (a: i32) (b: i64) =\n  a + b\n"
    Assert.Contains("operator '+' needs both operands of the same type, got i32 and i64", e)
    Assert.Contains("at line 2, column 3", e)

[<Fact>]
let ``Comparison needs same type on both sides`` () =
    Assert.Contains("operator '<' needs both operands of the same type, got u8 and i32", typeError "let f (a: u8) =\n  a < 1\n")

[<Fact>]
let ``Arithmetic on bool is an error`` () =
    Assert.Contains("operator '+' needs a numeric type, got bool", typeError "let f =\n  true + false\n")

[<Fact>]
let ``Logical and on integers is an error`` () =
    Assert.Contains("operator '&&' needs bool, got i32", typeError "let f =\n  1 && true\n")

[<Fact>]
let ``not on integer is an error`` () =
    Assert.Contains("'not' needs bool, got i32", typeError "let f =\n  not 1\n")

[<Fact>]
let ``Bitwise ops need integers`` () =
    Assert.Contains("operator '&&&' needs an integer type, got double", typeError "let f =\n  1.0 &&& 2.0\n")
    Assert.Contains("operator '~~~' needs an integer type, got bool", typeError "let f =\n  ~~~true\n")

[<Fact>]
let ``Shift amount must have the same type`` () =
    Assert.Contains("operator '<<<' needs both operands of the same type, got u8 and i32", typeError "let f (a: u8) =\n  a <<< 1\n")

[<Fact>]
let ``Negating unsigned is an error`` () =
    Assert.Contains("unary '-' needs a signed numeric type, got u32", typeError "let f (a: u32) =\n  -a\n")

[<Fact>]
let ``Conversion from bool to float is an error`` () =
    Assert.Contains("cannot convert bool to double", typeError "let f =\n  double true\n")

[<Fact>]
let ``Constraint on unannotated params is checked at call sites`` () =
    let source = "let add x y =\n  x + y\n\nlet main args =\n  let r = add true false\n  0\n"
    Assert.Contains("operator '+' needs a numeric type, got bool", typeError source)

[<Fact>]
let ``Comparing chars is allowed`` () =
    Assert.Equal(Bool, returnTypeOf "f" "let f (c: char) =\n  c >= 'a' && c <= 'z'\n")

[<Fact>]
let ``Entry point returning bool is an error`` () =
    Assert.Contains("must return i32", typeError "let main args =\n  1 < 2\n")

let private mainBody (defs: TopLevelDef list) = (functionNamed "main" defs).Body |> List.last

[<Fact>]
let ``User definition in the same file shadows a conversion`` () =
    match compile "let double x =\n  x + x\n\nlet main args =\n  double 21\n" with
    | Ok defs ->
        match (mainBody defs).Expr with
        | Ast.FunctionCallExpression call -> Assert.EndsWith("double", call.FunctionName)
        | other -> Assert.Fail($"expected call, got {other}")
    | Error e -> Assert.Fail(e)

[<Fact>]
let ``User definition in an opened module shadows a conversion`` () =
    let result =
        compileSource [
            "math.fu", "mod Math\n\nlet double x =\n  x + x\n"
            "main.fu", "open Math\n\nlet main args =\n  double 21\n" ]
    match result with
    | Ok defs ->
        match (mainBody defs).Expr with
        | Ast.FunctionCallExpression call -> Assert.Equal("Math.double", call.FunctionName)
        | other -> Assert.Fail($"expected call, got {other}")
    | Error e -> Assert.Fail(e)

[<Fact>]
let ``Definition in a module that is not opened leaves the conversion alone`` () =
    let result =
        compileSource [
            "math.fu", "mod Math\n\nlet double x =\n  x + x\n"
            "main.fu", "let main args =\n  i32 (double 21)\n" ]
    match result with
    | Ok defs ->
        match (mainBody defs).Expr with
        | Ast.ConversionExpression (I32, { Expr = Ast.ConversionExpression (Double, _) }) -> ()
        | other -> Assert.Fail($"expected nested conversions, got {other}")
    | Error e -> Assert.Fail(e)
