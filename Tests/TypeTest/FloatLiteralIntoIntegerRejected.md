# FloatLiteralIntoIntegerRejected

## Description
A float literal cannot initialize an integer variable (`let x : i32 = 1.5;`). BabyPenguin rejects.

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin — captured 2026-11-25; pre-existing). EmperorPenguin has no type/range check at this position (it binds every numeric literal as i64 and re-types the constant in the destination register without asking whether it fits), so the program compiles and runs with a wrong value. Should turn green once EmperorPenguin applies the same rule as BabyPenguin.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let x : i32 = 1.5;
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
