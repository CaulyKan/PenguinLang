# FloatComparedWithIntegerLiteral

## Description
Comparing a `double` with an INTEGER literal is a numeric comparison at the wider (double) type and must compile: `if (f > 1)` with `f : f64` is true for `f = 1.5`.

FIXED on both compilers (2026-11-27, F2e numeric-conversion round): `emit_binop`'s comparison
branch no longer coerces both sides to the LEFT operand's LLVM type. It computes a common numeric
type first — any `double` wins, else any `float`, else the wider integer (left wins ties) — then
converts each operand from its own IR type through `coerce_numeric` (int→float is
`sitofp`/`uitofp`). Before this an integer constant compared against a double emitted
`zext i32 ... to double`, which clang rejected with "invalid cast opcode". The same promotion also
fixed the sign direction of mixed-width integer comparisons (`0 < -1i32` zero-extended the right
side to 4294967295).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let f : f64 = 1.5;
    if (f > 1) { println("gt"); } else { println("le"); }
    if (f > 1.0) { println("gt2"); } else { println("le2"); }
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `gt
gt2
`
ExpectedStderr: DISCARD
