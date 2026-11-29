# NegativeLiteralIntoUnsignedRejected

## Description
A negative integer literal cannot initialize an unsigned variable: -1 is outside `u64`. BabyPenguin rejects. (A negated literal binds as a unary minus of a literal, so this is a separate path from a plain out-of-range literal.)

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin — captured 2026-11-25; pre-existing). EmperorPenguin has no type/range check at this position (it binds every numeric literal as i64 and re-types the constant in the destination register without asking whether it fits), so the program compiles and runs with a wrong value. Should turn green once EmperorPenguin applies the same rule as BabyPenguin.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let x : u64 = -1;
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
