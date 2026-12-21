module Furst.Tests.RoundtripTests

open System.IO
open Xunit
open Ast
open RowParser
open TokenCombinators
open Lowered

let lower (source: string) =
    match Lexer.tokenise "test.fu" source with
    | Error e -> failwith $"Parse error: {e}"
    | Ok rows ->
        let nodes =
            match RowParser.parseFile rows emptyState with
            | Error e -> failwith $"AST error: {e.Message}"
            | Ok (nodes, _) -> nodes
        match Pipeline.lower { ProjectType = Types.Executable; EntryPoint = Some Pipeline.EntryPointName; ModulePath = Types.ModulePath [] } nodes with
        | Ok defs -> defs
        | Error e -> failwith $"Type error: {e}"

let roundtrip (source: string) =
    let defs = lower source
    let tmp = Path.GetTempFileName() + ".fso"
    try
        FsoWriter.writeFso tmp "test.fu" Map.empty defs
        let bytes = File.ReadAllBytes(tmp)
        // verify header
        Assert.Equal(byte 'F', bytes.[0])
        Assert.Equal(byte 'S', bytes.[1])
        Assert.Equal(byte 'O', bytes.[2])
        Assert.Equal(0uy, bytes.[3])
        Assert.Equal(1uy, bytes.[4]) // version low byte
        Assert.Equal(0uy, bytes.[5]) // version high byte
        // parse protobuf from offset 8
        let protoBytes = bytes.[8..]
        Furst.FurstModule.Parser.ParseFrom(protoBytes)
    finally
        if File.Exists(tmp) then File.Delete(tmp)

[<Fact>]
let ``Roundtrip simple function with body`` () =
    let m = roundtrip """
let add x y =
  x + y
"""
    Assert.Equal("test.fu", m.SourceFile)
    Assert.Equal(1, m.Definitions.Count)
    let fn = m.Definitions.[0].Function
    Assert.Equal("add", fn.Name)
    Assert.Equal(2, fn.Parameters.Count)
    Assert.Equal("x", fn.Parameters.[0].Name)
    Assert.Equal("y", fn.Parameters.[1].Name)
    // body should have the operation
    Assert.True(fn.Body.Count > 0, "body should not be empty")
    Assert.Equal(Furst.Expression.KindOneofCase.Operation, fn.Body.[0].KindCase)

[<Fact>]
let ``Roundtrip nested function produces hoisted def`` () =
    let m = roundtrip """
let outer x =
  let inner y =
    y
  inner 5
"""
    let names = [ for d in m.Definitions -> d.Function.Name ]
    Assert.Contains("outer$inner", names)
    Assert.Contains("outer", names)

[<Fact>]
let ``Roundtrip preserves function call in body`` () =
    let m = roundtrip """
let outer x =
  let inner y =
    y
  inner 5
"""
    let outer = m.Definitions |> Seq.find (fun d -> d.Function.Name = "outer")
    let hasCall =
        outer.Function.Body |> Seq.exists (fun e ->
            e.KindCase = Furst.Expression.KindOneofCase.FunctionCall
            && e.FunctionCall.Name = "outer$inner")
    Assert.True(hasCall, "outer body should call outer$inner (mangled name)")

[<Fact>]
let ``Roundtrip multiple functions`` () =
    let m = roundtrip """
let foo a =
  a

let bar b =
  b

let baz c =
  c
"""
    Assert.Equal(3, m.Definitions.Count)
    let names = [ for d in m.Definitions -> d.Function.Name ]
    Assert.Contains("foo", names)
    Assert.Contains("bar", names)
    Assert.Contains("baz", names)

[<Fact>]
let ``Roundtrip literal values preserved`` () =
    let m = roundtrip "let x = 42"
    let fn = m.Definitions.[0].Function
    Assert.Equal("x", fn.Name)
    let lit = fn.Body.[0]
    Assert.Equal(Furst.Expression.KindOneofCase.Literal, lit.KindCase)
    Assert.Equal(42, lit.Literal.IntLiteral)

[<Fact>]
let ``Roundtrip binary op in multiline body`` () =
    let m = roundtrip """
let f a b =
  a + b
"""
    let fn = m.Definitions.[0].Function
    Assert.Equal(2, fn.Parameters.Count)
    let body = fn.Body.[0]
    Assert.Equal(Furst.Expression.KindOneofCase.Operation, body.KindCase)
    Assert.Equal(Furst.Operator.OpAdd, body.Operation.Op)

[<Fact>]
let ``Roundtrip chain of binary ops in multiline body`` () =
    let m = roundtrip """
let f a b c =
  a + b + c
"""
    let fn = m.Definitions.[0].Function
    Assert.Equal(3, fn.Parameters.Count)
    // body is a nested operation: (a + b) + c
    let body = fn.Body.[0]
    Assert.Equal(Furst.Expression.KindOneofCase.Operation, body.KindCase)
    // left side should also be an operation (left-associative)
    Assert.Equal(Furst.Expression.KindOneofCase.Operation, body.Operation.Left.KindCase)

[<Fact>]
let ``Roundtrip big script with nested functions and calls`` () =
    let m = roundtrip """
let compute a =
  let step1 x =
    x + 1
  let step2 y =
    y + 2
  step1 a

let main args =
  compute 7
"""
    let names = [ for d in m.Definitions -> d.Function.Name ]
    Assert.Contains("compute$step1", names)
    Assert.Contains("compute$step2", names)
    Assert.Contains("compute", names)
    Assert.Contains("main", names)

    // step1 body should have an operation (x + 1)
    let step1 = m.Definitions |> Seq.find (fun d -> d.Function.Name = "compute$step1")
    Assert.True(
        step1.Function.Body |> Seq.exists (fun e ->
            e.KindCase = Furst.Expression.KindOneofCase.Operation),
        "step1 body should contain x + 1 operation")

    // main body should call compute
    let main = m.Definitions |> Seq.find (fun d -> d.Function.Name = "main")
    Assert.True(
        main.Function.Body |> Seq.exists (fun e ->
            e.KindCase = Furst.Expression.KindOneofCase.FunctionCall
            && e.FunctionCall.Name = "compute"),
        "main should call compute")

[<Fact>]
let ``Roundtrip FSO header is exactly 8 bytes`` () =
    let defs = lower "let x = 1"
    let tmp = Path.GetTempFileName() + ".fso"
    try
        FsoWriter.writeFso tmp "test.fu" Map.empty defs
        let bytes = File.ReadAllBytes(tmp)
        // must be at least 8 bytes
        Assert.True(bytes.Length >= 8, "FSO file must be at least 8 bytes")
        // magic
        Assert.Equal<byte>(byte 'F', bytes.[0])
        Assert.Equal<byte>(byte 'S', bytes.[1])
        Assert.Equal<byte>(byte 'O', bytes.[2])
        Assert.Equal<byte>(0uy, bytes.[3])
        // version 1
        Assert.Equal<byte>(1uy, bytes.[4])
        Assert.Equal<byte>(0uy, bytes.[5])
        // reserved
        Assert.Equal<byte>(0uy, bytes.[6])
        Assert.Equal<byte>(0uy, bytes.[7])
    finally
        if File.Exists(tmp) then File.Delete(tmp)

[<Fact>]
let ``Roundtrip private function sets is_private`` () =
    let source = """
private let helper x =
  x + 1
"""
    let defs =
        match Lexer.tokenise "test.fu" source with
        | Error e -> failwith $"Parse error: {e}"
        | Ok rows ->
            let nodes =
                match RowParser.parseFile rows emptyState with
                | Error e -> failwith $"AST error: {e.Message}"
                | Ok (nodes, _) -> nodes
            match Pipeline.lower { ProjectType = Types.Executable; EntryPoint = Some Pipeline.EntryPointName; ModulePath = Types.ModulePath [] } nodes with
            | Ok defs -> defs
            | Error e -> failwith $"Type error: {e}"
    let tmp = Path.GetTempFileName() + ".fso"
    try
        FsoWriter.writeFso tmp "test.fu" Map.empty defs
        let bytes = File.ReadAllBytes(tmp)
        let protoBytes = bytes.[8..]
        let m = Furst.FurstModule.Parser.ParseFrom(protoBytes)
        let fn = m.Definitions.[0].Function
        Assert.True(fn.IsPrivate, "private function should have is_private=true")
    finally
        if File.Exists(tmp) then File.Delete(tmp)

[<Fact>]
let ``Roundtrip preserves module_path`` () =
    let source = """
let add x y =
  x + y
"""
    let defs =
        match Lexer.tokenise "test.fu" source with
        | Error e -> failwith $"Parse error: {e}"
        | Ok rows ->
            let nodes =
                match RowParser.parseFile rows emptyState with
                | Error e -> failwith $"AST error: {e.Message}"
                | Ok (nodes, _) -> nodes
            let ctx: Types.CompileContext = { ProjectType = Types.Executable; EntryPoint = Some Pipeline.EntryPointName; ModulePath = Types.ModulePath ["Math"; "Utils"] }
            match Pipeline.lower ctx nodes with
            | Ok defs -> defs
            | Error e -> failwith $"Type error: {e}"
    let tmp = Path.GetTempFileName() + ".fso"
    try
        FsoWriter.writeFso tmp "test.fu" Map.empty defs
        let bytes = File.ReadAllBytes(tmp)
        let protoBytes = bytes.[8..]
        let m = Furst.FurstModule.Parser.ParseFrom(protoBytes)
        let fn = m.Definitions.[0].Function
        Assert.Equal(2, fn.ModulePath.Count)
        Assert.Equal("Math", fn.ModulePath.[0])
        Assert.Equal("Utils", fn.ModulePath.[1])
    finally
        if File.Exists(tmp) then File.Delete(tmp)

let private bodyOf (name: string) (m: Furst.FurstModule) =
    let fn = m.Definitions |> Seq.find (fun d -> d.Function.Name = name)
    fn.Function.Body.[fn.Function.Body.Count - 1]

[<Fact>]
let ``Roundtrip comparison has bool resolved type and op code`` () =
    let m = roundtrip "let f (a: u8) (b: u8) =\n  a < b\n"
    let body = bodyOf "f" m
    Assert.Equal(Furst.Operator.OpLt, body.Operation.Op)
    Assert.Equal(Furst.BuiltinType.Types.Kind.Bool, body.ResolvedType.Builtin.Kind)
    Assert.Equal(Furst.BuiltinType.Types.Kind.U8, body.Operation.Left.ResolvedType.Builtin.Kind)

[<Fact>]
let ``Roundtrip sized literals use int64 and uint64 fields`` () =
    let m = roundtrip "let a =\n  -5y\n\nlet b =\n  250uy\n\nlet c =\n  'x'\n\nlet d =\n  false\n"
    Assert.Equal(-5L, (bodyOf "a" m).Literal.Int64Literal)
    Assert.Equal(Furst.BuiltinType.Types.Kind.I8, (bodyOf "a" m).ResolvedType.Builtin.Kind)
    Assert.Equal(250UL, (bodyOf "b" m).Literal.Uint64Literal)
    Assert.Equal(Furst.BuiltinType.Types.Kind.U8, (bodyOf "b" m).ResolvedType.Builtin.Kind)
    Assert.Equal(uint32 'x', (bodyOf "c" m).Literal.CharLiteral)
    Assert.Equal(Furst.LiteralValue.KindOneofCase.BoolLiteral, (bodyOf "d" m).Literal.KindCase)

[<Fact>]
let ``Roundtrip conversion and unary operations`` () =
    let m = roundtrip "let f (a: i32) =\n  u8 a\n\nlet g (b: bool) =\n  not b\n\nlet h (c: i64) =\n  -c\n"
    let conversion = (bodyOf "f" m).Conversion
    Assert.Equal(Furst.BuiltinType.Types.Kind.U8, conversion.Target.Builtin.Kind)
    Assert.Equal(Furst.BuiltinType.Types.Kind.I32, conversion.Operand.ResolvedType.Builtin.Kind)
    Assert.Equal(Furst.UnaryOperation.Types.Kind.Not, (bodyOf "g" m).Unary.Op)
    Assert.Equal(Furst.UnaryOperation.Types.Kind.Negate, (bodyOf "h" m).Unary.Op)
    Assert.Equal(Furst.BuiltinType.Types.Kind.I64, (bodyOf "h" m).ResolvedType.Builtin.Kind)

[<Fact>]
let ``Every expression carries its own source location`` () =
    let m = roundtrip "let f a b =\n  let q = a / b\n  q + 1\n"
    let fn = m.Definitions.[0].Function
    let letBinding = fn.Body.[0]
    Assert.Equal((2L, 3L), (letBinding.Location.StartLine, letBinding.Location.StartCol))
    let division = letBinding.LetBinding.Value
    Assert.Equal((2L, 11L, 2L, 16L), (division.Location.StartLine, division.Location.StartCol, division.Location.EndLine, division.Location.EndCol))
    let divisor = division.Operation.Right
    Assert.Equal((2L, 15L), (divisor.Location.StartLine, divisor.Location.StartCol))
    let sum = fn.Body.[1]
    Assert.Equal((3L, 3L), (sum.Location.StartLine, sum.Location.StartCol))
    Assert.Equal((3L, 7L), (sum.Operation.Right.Location.StartLine, sum.Operation.Right.Location.StartCol))

[<Fact>]
let ``Roundtrip extern keeps its C symbol and types`` () =
    let m = roundtrip "extern \"write\" cWrite (fd: i32) (count: u64) : i64\n"
    Assert.Equal(1, m.Definitions.Count)
    let ext = m.Definitions.[0].ExternDef
    Assert.Equal("cWrite", ext.Name)
    Assert.Equal("write", ext.Symbol)
    Assert.Equal(Furst.BuiltinType.Types.Kind.I64, ext.ReturnType.Builtin.Kind)
    Assert.Equal<Furst.BuiltinType.Types.Kind list>(
        [ Furst.BuiltinType.Types.Kind.I32; Furst.BuiltinType.Types.Kind.U64 ],
        ext.Parameters |> Seq.map _.Type.Builtin.Kind |> Seq.toList)

[<Fact>]
let ``Roundtrip keeps a byte string's bytes and slice type`` () =
    let m = roundtrip "let greeting () = b\"hi\\n\"\n"
    let literal = m.Definitions.[0].Function.Body.[0]
    Assert.Equal<byte[]>([| 104uy; 105uy; 10uy |], literal.Literal.BytesLiteral.ToByteArray())
    Assert.Equal(Furst.BuiltinType.Types.Kind.Slice, literal.ResolvedType.Builtin.Kind)

[<Fact>]
let ``Roundtrip keeps an array's elements, element type and size`` () =
    let m = roundtrip "let rows () = [[1; 2]; [3; 4]; [5; 6]]\n"
    let rows = m.Definitions.[0].Function.Body.[0]
    Assert.Equal(3, rows.ArrayConstruct.Elements.Count)
    Assert.Equal(4, rows.ArrayConstruct.Elements.[1].ArrayConstruct.Elements.[1].Literal.IntLiteral)
    Assert.Equal(3L, rows.ResolvedType.Array.Size)
    Assert.Equal(2L, rows.ResolvedType.Array.Element.Array.Size)
    Assert.Equal(Furst.BuiltinType.Types.Kind.I32, rows.ResolvedType.Array.Element.Array.Element.Builtin.Kind)

/// The first expression of function `name`, compiled with the built-ins in scope
let private compiledBody (name: string) (source: string) =
    let defs =
        match Furst.Tests.CompileHelper.compileSource [ "main.fu", $"{source}\n\nlet main args = 0\n" ] with
        | Ok defs -> defs
        | Error e -> failwith e
    let tmp = Path.GetTempFileName() + ".fso"
    try
        FsoWriter.writeFso tmp "main.fu" Map.empty defs
        let m = Furst.FurstModule.Parser.ParseFrom(File.ReadAllBytes(tmp).[8..])
        m.Definitions |> Seq.pick (fun d -> if d.Function <> null && d.Function.Name = name then Some d.Function.Body.[0] else None)
    finally
        File.Delete tmp

[<Fact>]
let ``Roundtrip writes Slice.length as a slice operation`` () =
    let length = compiledBody "count" "let count (s: Slice<u8>) = Slice.length s"
    Assert.Equal(Furst.Expression.KindOneofCase.SliceOperation, length.KindCase)
    Assert.Equal(Furst.SliceOperation.Types.Kind.Length, length.SliceOperation.Op)
    Assert.Equal(Furst.BuiltinType.Types.Kind.I64, length.ResolvedType.Builtin.Kind)

[<Fact>]
let ``Roundtrip writes Array.fill as its value and the array's type`` () =
    let fill = compiledBody "zeros" "let zeros () : u8[4096] = Array.fill 0uy"
    Assert.Equal(Furst.Expression.KindOneofCase.ArrayFill, fill.KindCase)
    Assert.Equal(0UL, fill.ArrayFill.Value.Literal.Uint64Literal)
    Assert.Equal(4096L, fill.ResolvedType.Array.Size)
    Assert.Equal(Furst.BuiltinType.Types.Kind.U8, fill.ResolvedType.Array.Element.Builtin.Kind)

[<Fact>]
let ``Roundtrip writes Slice.ofArray with the array's type`` () =
    let length = compiledBody "count" "let count (xs: u8[16]) = Slice.length (Slice.ofArray xs)"
    let slice = length.SliceOperation.Arguments.[0]
    Assert.Equal(Furst.SliceOperation.Types.Kind.OfArray, slice.SliceOperation.Op)
    Assert.Equal(Furst.BuiltinType.Types.Kind.U8, slice.SliceOperation.Element.Builtin.Kind)
    Assert.Equal(16L, slice.SliceOperation.Arguments.[0].ResolvedType.Array.Size)
    Assert.Equal(Furst.BuiltinType.Types.Kind.Slice, slice.ResolvedType.Builtin.Kind)

[<Fact>]
let ``Roundtrip writes Slice.clamp with both bounds and the slice`` () =
    let clamp = compiledBody "middle" "let middle (s: Slice<u8>) = Slice.clamp 1L 2L s"
    Assert.Equal(Furst.SliceOperation.Types.Kind.Clamp, clamp.SliceOperation.Op)
    Assert.Equal(Furst.BuiltinType.Types.Kind.U8, clamp.SliceOperation.Element.Builtin.Kind)
    Assert.Equal(3, clamp.SliceOperation.Arguments.Count)
    Assert.Equal(2L, clamp.SliceOperation.Arguments.[1].Literal.Int64Literal)
    Assert.Equal(Furst.BuiltinType.Types.Kind.Slice, clamp.ResolvedType.Builtin.Kind)
