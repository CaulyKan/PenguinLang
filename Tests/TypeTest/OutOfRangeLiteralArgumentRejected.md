# OutOfRangeLiteralArgumentRejected

## Description
An integer literal that does not fit the parameter'\''s integer type must be rejected: 300 is outside `u8`. BabyPenguin rejects with `Cant cast type u16 to u8` (it types the literal by the smallest type that holds it). RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin — captured 2026-11-25; pre-existing). EmperorPenguin has no type/range check at this position (it binds every numeric literal as i64 and re-types the constant in the destination register without asking whether it fits), so the program compiles and runs with a wrong value. Should turn green once EmperorPenguin applies the same rule as BabyPenguin.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
fun f(x: u8) -> u64 { return x; }
initial {
    println(cast<string>(f(300)));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
