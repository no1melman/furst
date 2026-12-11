module ExternTests

open Xunit
open Types
open Ast

let private parse (source: string) =
    match Lexer.tokenise "test" source with
    | Error e -> failwith $"lex failed: {e}"
    | Ok rows ->
        match RowParser.parseFile rows TokenCombinators.emptyState with
        | Ok (nodes, _) -> nodes |> List.map _.Expr
        | Error e -> failwith $"parse failed: {e.Message}"

let private parameter name typeDef : ParameterExpression = { Name = Word name; Type = typeDef }

[<Fact>]
let ``Extern without a C symbol uses its own name`` () =
    match parse "extern write (fd: i32) (buf: RawPtr<u8>) (count: u64) : i64" with
    | [ ExternDeclaration details ] ->
        Assert.Equal("write", details.Identifier)
        Assert.Equal("write", details.Symbol)
        Assert.Equal<ParameterExpression list>(
            [ parameter "fd" I32; parameter "buf" (Applied (UserDefined "RawPtr", [ U8 ])); parameter "count" U64 ],
            details.Parameters)
        Assert.Equal(I64, details.ReturnType)
        Assert.Equal(Visibility.Public, details.Visibility)
    | other -> Assert.Fail $"unexpected {other}"

[<Fact>]
let ``Extern with a C symbol keeps both names`` () =
    match parse "extern \"furst_rt_write\" rtWrite (fd: i32) : i64" with
    | [ ExternDeclaration details ] ->
        Assert.Equal("rtWrite", details.Identifier)
        Assert.Equal("furst_rt_write", details.Symbol)
    | other -> Assert.Fail $"unexpected {other}"

[<Fact>]
let ``Unit parentheses declare a C function without parameters`` () =
    match parse "extern \"getpid\" cGetPid () : i32" with
    | [ ExternDeclaration details ] -> Assert.Equal<ParameterExpression list>([ parameter "_" Unit ], details.Parameters)
    | other -> Assert.Fail $"unexpected {other}"

[<Fact>]
let ``Private extern`` () =
    match parse "private extern getpid () : i32" with
    | [ ExternDeclaration details ] -> Assert.Equal(Visibility.Private, details.Visibility)
    | other -> Assert.Fail $"unexpected {other}"

[<Fact>]
let ``Extern inside a mod, next to a function`` () =
    match parse "mod Process\n  extern getpid () : i32\n  let processId () = getpid ()\n" with
    | [ ModuleDeclaration ([ "Process" ], [ { Expr = ExternDeclaration _ }; { Expr = FunctionDefinitionExpression _ } ]) ] -> ()
    | other -> Assert.Fail $"unexpected {other}"

[<Fact>]
let ``A name starting with extern is an ordinary name`` () =
    match parse "let external = 1" with
    | [ LetBindingExpression binding ] -> Assert.Equal("external", binding.Name)
    | other -> Assert.Fail $"unexpected {other}"
