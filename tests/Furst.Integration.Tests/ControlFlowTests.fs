module Furst.Integration.ControlFlowTests

open Xunit
open Furst.Integration.TestHelper

let private run (source: string) =
    let fixture = createProject "controlflow" "executable" [ "main.fu", source ]
    let result = runProject fixture
    cleanup fixture
    result

let private build (source: string) =
    let fixture = createProject "controlflow" "executable" [ "main.fu", source ]
    let result = buildProject fixture
    cleanup fixture
    result

[<Fact>]
let ``Fibonacci`` () =
    let result = run """
let rec fib n =
    if n < 2 then n
    else fib (n - 1) + fib (n - 2)

let main args =
    fib 12
"""
    Assert.Equal(144, result.ExitCode)

[<Fact>]
let ``Greatest common divisor`` () =
    let result = run """
let rec gcd a b =
    if b = 0 then a else gcd b (a % b)

let main args =
    gcd 1071 462
"""
    Assert.Equal(21, result.ExitCode)

[<Fact>]
let ``Factorial mod 256`` () =
    let result = run """
let rec factorial (n: i64) =
    if n <= 1L then 1L else n * factorial (n - 1L)

let main args =
    i32 (factorial 10L % 256L)
"""
    // 3628800 % 256
    Assert.Equal(0, result.ExitCode)

[<Fact>]
let ``Mutual recursion with let rec and`` () =
    let result = run """
let rec isEven n = if n = 0 then true else isOdd (n - 1)
and isOdd n = if n = 0 then false else isEven (n - 1)

let main args =
    i32 (isEven 10) + i32 (isOdd 7) * 2 + i32 (isEven 3) * 4
"""
    Assert.Equal(3, result.ExitCode)

[<Fact>]
let ``Self tail call runs ten million iterations without growing the stack`` () =
    let result = run """
let rec loop (acc: i64) (n: i64) =
    if n = 0L then acc
    else
        let next = acc + n
        loop next (n - 1L)

let main args =
    i32 (loop 0L 10_000_000L % 256L)
"""
    // 10_000_000 * 10_000_001 / 2 = 50_000_005_000_000, mod 256
    Assert.Equal(64, result.ExitCode)

[<Fact>]
let ``Nested recursive function passes captured variables on recursive calls`` () =
    let result = run """
let sumBelow limit =
    let rec go acc n =
        if n = limit then acc
        else go (acc + n) (n + 1)
    go 0 0

let main args =
    sumBelow 10
"""
    Assert.Equal(45, result.ExitCode)

[<Fact>]
let ``If elif else with indented branches`` () =
    let result = run """
let classify n =
    if n < 0 then
        1
    elif n = 0 then
        2
    else
        let doubled = n * 2
        doubled + 1

let main args =
    classify (-5) * 100 + classify 0 * 10 + classify 3
"""
    // 100 + 20 + 7
    Assert.Equal(127, result.ExitCode)

[<Fact>]
let ``If as a function argument and as a let value`` () =
    let result = run """
let abs x = if x < 0 then -x else x

let main args =
    let picked = if abs (-3) = 3 then 10 else 20
    abs (if picked = 10 then -7 else 7) + picked
"""
    Assert.Equal(17, result.ExitCode)

[<Fact>]
let ``Unit functions sequence and ignore discards values`` () =
    let result = run """
let check (x: i32) =
    if x > 100 then ignore (x / 0)

let twice (x: i32) =
    check x
    check (x + 1)
    ()

let main args =
    twice 5
    ignore (twice 6)
    ignore 42
    7
"""
    Assert.Equal(7, result.ExitCode)

[<Fact>]
let ``Discarded value fails to build`` () =
    let result = build """
let main args =
    1 + 2
    0
"""
    Assert.NotEqual(0, result.ExitCode)
    Assert.Contains("value is discarded; use `ignore`", result.Stdout + result.Stderr)

[<Fact>]
let ``If condition must be bool`` () =
    let result = build """
let main args =
    if 1 then 2 else 3
"""
    Assert.NotEqual(0, result.ExitCode)
    Assert.Contains("'if' condition needs bool, got i32", result.Stdout + result.Stderr)

[<Fact>]
let ``If branches must have the same type`` () =
    let result = build """
let main args =
    if true then 2 else false
"""
    Assert.NotEqual(0, result.ExitCode)
    Assert.Contains("'if' branches must have the same type", result.Stdout + result.Stderr)

[<Fact>]
let ``If without else must be unit`` () =
    let result = build """
let pick x =
    if x > 0 then 1

let main args =
    0
"""
    Assert.NotEqual(0, result.ExitCode)
    Assert.Contains("without 'else'", result.Stdout + result.Stderr)

[<Fact>]
let ``Recursion without rec fails to build`` () =
    let result = build """
let countdown n =
    if n = 0 then 0 else countdown (n - 1)

let main args =
    countdown 3
"""
    Assert.NotEqual(0, result.ExitCode)
    Assert.Contains("'let rec'", result.Stdout + result.Stderr)

[<Fact>]
let ``Identifiers starting with keywords`` () =
    let result = run """
let letter x = x + 1
let model x = x * 2
let typeName x = x + 3
let iffy x = x - 1
let recurse x = x + 10

let main args =
    let android = 5
    let elsewhere = 6
    model (letter android) + typeName elsewhere + iffy (recurse 0)
"""
    // 12 + 9 + 9
    Assert.Equal(30, result.ExitCode)

[<Fact>]
let ``Same let name with different types in sibling branches`` () =
    let result = run """
let pick (c: bool) =
  if c then
    let v = 2.75
    i32 (v * 2.0)
  else
    let v = 7
    v

let main args =
  pick true + pick false
"""
    // 5 + 7
    Assert.Equal(12, result.ExitCode)

[<Fact>]
let ``Nested functions capture enclosing let values`` () =
    let result = run """
let outer (n: i64) =
  let step = 3
  let rec go acc i =
    if i > n then acc else go (acc + step) (i + 1L)
  let twice v =
    go v 0L + go 0 0L
  twice 1

let main args =
  let k = 2
  let scale x =
    x * k
  scale (outer 4L)
"""
    // go sums step five times: (1 + 15) + 15 = 31, doubled
    Assert.Equal(62, result.ExitCode)
