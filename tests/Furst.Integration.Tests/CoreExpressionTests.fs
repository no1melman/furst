module Furst.Integration.CoreExpressionTests

open Xunit
open Furst.Integration.TestHelper

let private run (source: string) =
    let fixture = createProject "coreexpr" "executable" [ "main.fu", source ]
    let result = runProject fixture
    cleanup fixture
    result

let private build (source: string) =
    let fixture = createProject "coreexpr" "executable" [ "main.fu", source ]
    let result = buildProject fixture
    cleanup fixture
    result

[<Fact>]
let ``Bool converts to 1 and 0`` () =
    let result = run """
let main args =
  i32 true * 10 + i32 false
"""
    Assert.Equal(10, result.ExitCode)

[<Fact>]
let ``Comparisons observed through exit code`` () =
    let result = run """
let main args =
  i32 (3 < 5) + i32 (5 <= 5) * 2 + i32 (2 > 7) * 4 + i32 (7 >= 9) * 8 + i32 (4 = 4) * 16 + i32 (4 <> 4) * 32
"""
    Assert.Equal(19, result.ExitCode)

[<Fact>]
let ``Unsigned comparison treats high bit as large`` () =
    let result = run """
let main args =
  i32 (200uy > 100uy) + i32 (-56y > 100y) * 2
"""
    Assert.Equal(1, result.ExitCode)

[<Fact>]
let ``Logical operators short circuit`` () =
    let result = run """
let main args =
  let skipped = false && 1 / 0 = 0
  let taken = true || 1 / 0 = 0
  i32 skipped + i32 taken * 2 + i32 (not false) * 4
"""
    Assert.Equal(6, result.ExitCode)

[<Fact>]
let ``Division and remainder`` () =
    let result = run """
let main args =
  let signed = -7 / 2 + -7 % 3
  let unsigned = i32 (250uy / 3uy) + i32 (250uy % 7uy)
  signed + unsigned
"""
    // -3 + -1 + 83 + 5
    Assert.Equal(84, result.ExitCode)

[<Fact>]
let ``Division by zero panics with source location`` () =
    let result = run """
let divide a b =
  a / b

let main args =
  divide 7 0
"""
    Assert.Equal(101, result.ExitCode)
    Assert.Contains("panic: division by zero", result.Stdout + result.Stderr)
    Assert.Contains("main.fu:3:3", result.Stdout + result.Stderr)

[<Fact>]
let ``Division by zero panic points at the division expression`` () =
    let result = run """
let divide a b =
  let offset = 1
  offset + a / b

let main args =
  divide 7 0
"""
    Assert.Equal(101, result.ExitCode)
    Assert.Contains("main.fu:4:12", result.Stdout + result.Stderr)

[<Fact>]
let ``Signed division of minimum by minus one wraps`` () =
    let result = run """
let divide (a: i8) (b: i8) =
  a / b

let main args =
  i32 (u8 (divide (-128y) (-1y)))
"""
    Assert.Equal(128, result.ExitCode)

[<Fact>]
let ``Integer widths wrap on overflow`` () =
    let result = run """
let main args =
  i32 (250uy + 10uy) + i32 (u8 (127y + 1y))
"""
    // 4 + 128
    Assert.Equal(132, result.ExitCode)

[<Fact>]
let ``Literal suffixes hex and binary`` () =
    let result = run """
let main args =
  i32 (0xF0uy ||| 0b0000_1010uy) - i32 (1_000L / 10L) + i32 (u8 2.75f)
"""
    // 250 - 100 + 2
    Assert.Equal(152, result.ExitCode)

[<Fact>]
let ``Out of range literal fails to build`` () =
    let result = build """
let main args =
  i32 300uy
"""
    Assert.NotEqual(0, result.ExitCode)
    Assert.Contains("out of range for u8", result.Stdout + result.Stderr)

[<Fact>]
let ``Bitwise operators and shifts`` () =
    let result = run """
let main args =
  let mask = (0xB4uy >>> 4uy) &&& 0x0Fuy
  let signed = i32 (-64y >>> 2y)
  let masked = i32 (1uy <<< 9uy)
  i32 mask + signed + masked + i32 (~~~0xFEuy) * 100 + (6 ^^^ 3)
"""
    // 11 + -16 + 2 + 100 + 5
    Assert.Equal(102, result.ExitCode)

[<Fact>]
let ``Conversions truncate extend and saturate`` () =
    let result = run """
let main args =
  let truncated = i32 (u8 300)
  let signExtended = i32 (i8 200uy)
  let saturated = i32 (u8 1000.0) + i32 (u8 (-5.0))
  let toward = i32 (-2.9)
  truncated + signExtended + saturated + toward + i32 (double 3)
"""
    // 44 + -56 + 255 + 0 + -2 + 3
    Assert.Equal(244, result.ExitCode)

[<Fact>]
let ``Chars are unicode scalar values`` () =
    let result = run """
let main args =
  i32 'A' - 65 + i32 ('\u{1F600}' = char 128512) + i32 '\n' + i32 (u8 (char 300))
"""
    // 0 + 1 + 10 + 44
    Assert.Equal(55, result.ExitCode)

[<Fact>]
let ``Mixed integer types fail to build`` () =
    let result = build """
let main args =
  let a = 1L
  i32 (a + 1)
"""
    Assert.NotEqual(0, result.ExitCode)
    Assert.Contains("same type", result.Stdout + result.Stderr)

[<Fact>]
let ``Precedence follows the F# table`` () =
    let result = run """
let main args =
  i32 (1 + 2 * 3 = 7 && 1 <<< 2 + 1 = 8 || false) + (1 ||| 6 &&& 3)
"""
    // true -> 1, 1 ||| (6 &&& 3) = 3
    Assert.Equal(4, result.ExitCode)

[<Fact>]
let ``Wildcard parameters and let bindings are ignored`` () =
    let result = run """
let f _ x =
  x

let g _ _ =
  7

let main args =
  let _ = g 1 2
  f 1 42
"""
    Assert.Equal(42, result.ExitCode)

[<Fact>]
let ``Function with a unit parameter is called with unit`` () =
    let result = run """
let seven () =
  7

let main args =
  seven ()
"""
    Assert.Equal(7, result.ExitCode)
