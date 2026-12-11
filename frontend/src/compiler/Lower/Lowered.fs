module Lowered

open Types
open Ast

type LoweredParam = {
    Name: string
    Type: TypeDefinitions
}

type LoweredFunctionDef = {
    Name: string
    ReturnType: TypeDefinitions
    Parameters: LoweredParam list
    Body: ExpressionNode list
    Location: SourceLocation
    ModulePath: ModulePath
    /// Names this function may refer to before they are declared: its `let rec ... and ...` group
    RecursiveGroup: string list
    /// Modules opened where this function is declared, oldest first
    Opens: string list list
    Visibility: Visibility
}

type LoweredStructDef = {
    Name: string
    Fields: (string * TypeDefinitions) list
    Location: SourceLocation
    ModulePath: ModulePath
}

type LoweredExternDef = {
    Name: string
    Symbol: string
    Parameters: LoweredParam list
    ReturnType: TypeDefinitions
    Location: SourceLocation
    ModulePath: ModulePath
    Visibility: Visibility
}

type TopLevelDef =
    | TopFunction of LoweredFunctionDef
    | TopExtern of LoweredExternDef
    | TopStruct of LoweredStructDef

let funcDetails (functionDef: FunctionDefinition) =
    let (FunctionDefinition details) = functionDef
    details
