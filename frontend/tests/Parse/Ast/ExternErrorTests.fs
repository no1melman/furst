module ExternErrorTests

open Xunit
open Types
open Furst.Tests.CompileHelper

let private parseError (source: string) =
    match Lexer.tokenise "test" source with
    | Error e -> failwith $"lex failed: {e}"
    | Ok rows ->
        match RowParser.parseFile rows TokenCombinators.emptyState with
        | Ok _ -> failwith "expected a parse error"
        | Error e -> e

[<Theory>]
[<InlineData("extern f x : i32", 10, "every `extern` parameter needs a type, e.g. `(count: i32)`")>]
[<InlineData("extern f (x: i32) y : i32", 19, "every `extern` parameter needs a type, e.g. `(count: i32)`")>]
[<InlineData("extern f (x: _) : i32", 10, "every `extern` parameter needs a type, e.g. `(count: i32)`")>]
[<InlineData("extern f : i32", 8, "an `extern` needs parameters; write `()` if the C function takes none")>]
[<InlineData("extern f (x: i32)", 8, "an `extern` needs a return type; write `: unit` if the C function returns nothing")>]
[<InlineData("extern f (x: i32) : _", 8, "an `extern` needs a return type; write `: unit` if the C function returns nothing")>]
[<InlineData("extern f (x: i32) : i32 = 1", 25, "an `extern` ends after its return type; it has no body")>]
[<InlineData("extern f<T> (x: T) : T", 9, "an `extern` can't be generic; a C function has fixed types")>]
[<InlineData("extern \"no good\" f () : i32", 8, "\"no good\" isn't a C function name")>]
[<InlineData("extern \"\" f () : i32", 8, "\"\" isn't a C function name")>]
[<InlineData("extern \"2fast\" f () : i32", 8, "\"2fast\" isn't a C function name")>]
let ``Malformed extern is an error at the offending token`` (source: string, column: int64, message: string) =
    let error = parseError source
    Assert.Equal(message, error.Message)
    Assert.Equal(Column column, error.Column)

[<Theory>]
[<InlineData("let main args =\n  extern getpid () : i32\n  0\n")>]
[<InlineData("let f =\n  extern getpid () : i32\n")>]
let ``Extern inside a let is an error`` (source: string) =
    let error = parseError source
    Assert.Equal("`extern` can't be declared inside a `let`; move it to the top of the file or `mod`", error.Message)
    Assert.Equal(Line 2L, error.Line)

[<Fact>]
let ``Rows indented under an extern are an error`` () =
    Assert.Contains("unexpected indented row", (parseError "extern getpid () : i32\n  1\n").Message)

[<Fact>]
let ``Underscore in the Furst name is an error, in the C symbol it isn't`` () =
    match Lexer.tokenise "test.fu" "extern \"a_b\" c_d () : i32" with
    | Ok _ -> Assert.Fail "expected a lex error"
    | Error e -> Assert.Equal("test.fu:1:14: identifiers can't contain '_'; write `cD`", e)

[<Fact>]
let ``Extern is rejected by the checker until it can be compiled`` () =
    match compileSource [ "main.fu", "extern getpid () : i32\n\nlet main args =\n  0\n" ] with
    | Ok _ -> Assert.Fail "expected a compile error"
    | Error e -> Assert.Contains("'getpid': `extern` isn't supported yet (EPICS 12.1)", e)
