module Furst.Tests.Compile.NameScopeTests

open Xunit
open Types
open Ast
open Lowered
open Furst.Tests.CompileHelper

let private bodyOf (name: string) (files: (string * string) list) : Expression =
    match compileSource files with
    | Error e -> failwith $"expected it to compile: {e}"
    | Ok defs -> defs |> List.pick (function TopFunction fn when fn.Name = name -> Some (List.last fn.Body).Expr | _ -> None)

let private calleeOf (name: string) (files: (string * string) list) =
    match bodyOf name files with
    | FunctionCallExpression call -> call.FunctionName
    | IdentifierExpression identifier -> identifier
    | other -> failwith $"expected a name or a call, got {other}"

let private first = "first.fu", "let size = 1\n\nlet pick (x: i32) = x\n"
let private second = "second.fu", "let size = 2\n\nlet pick (x: i64) = x\n"

[<Fact>]
let ``A name from the function's own module gets its full path`` () =
    Assert.Equal("Main.size", calleeOf "f" [ first; "main.fu", "open First\n\nlet size = 3\n\nlet f () = size\n" ])

[<Theory>]
[<InlineData("open First\nopen Second\n", "Second.pick")>]
[<InlineData("open Second\nopen First\n", "First.pick")>]
let ``The last open wins`` (opens: string, expected: string) =
    Assert.Equal(expected, calleeOf "f" [ first; second; "main.fu", $"{opens}\nlet f x = pick x\n" ])

[<Theory>]
[<InlineData("open First\nopen Second\n")>]
[<InlineData("open Second\nopen First\n")>]
let ``Inference and name resolution pick the same function`` (opens: string) =
    let files = [ first; second; "main.fu", $"{opens}\nlet f x = pick x\n" ]
    let expected = match calleeOf "f" files with "First.pick" -> I32 | _ -> I64
    match compileSource files with
    | Error e -> Assert.Fail e
    | Ok defs ->
        let f = defs |> List.pick (function TopFunction fn when fn.Name = "f" -> Some fn | _ -> None)
        Assert.Equal(expected, f.ReturnType)

[<Fact>]
let ``A let in one branch doesn't hide the opened name in the other`` () =
    let source = "open First\n\nlet f x =\n  x < 1 then size | size + 1\n"
    match bodyOf "f" [ first; "main.fu", source ] with
    | IfExpression { Then = [ { Expr = IdentifierExpression name } ] } -> Assert.Equal("First.size", name)
    | other -> Assert.Fail $"unexpected {other}"

[<Fact>]
let ``An open inside a mod stays in that mod`` () =
    let source = "mod Inner\n  open First\n  let f () = size\n\nlet g () = size\n"
    match compileSource [ first; "main.fu", source ] with
    | Ok _ -> Assert.Fail "expected a compile error"
    | Error e -> Assert.Contains("undeclared symbol 'size' in 'g'", e)

[<Fact>]
let ``A recursive entry point calls itself by its bare name`` () =
    match bodyOf "main" [ first; "main.fu", "let rec main args = First.size < 1 then main () | 9\n" ] with
    | IfExpression { Then = [ { Expr = FunctionCallExpression call } ] } -> Assert.Equal("main", call.FunctionName)
    | other -> Assert.Fail $"unexpected {other}"
