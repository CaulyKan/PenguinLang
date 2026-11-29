# OutOfRangeLiteralReturnRejected

## Description
An integer literal that does not fit the function'\''s return type must be rejected: 7000000000 is outside `i32`. BabyPenguin rejects. EmperorPenguin compiles it and the caller receives a truncated value (-1589934592).

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin — captured 2026-11-25; pre-existing). EmperorPenguin has no type/range check at this position (it binds every numeric literal as i64 and re-types the constant in the destination register without asking whether it fits), so the program compiles and runs with a wrong value. Should turn green once EmperorPenguin applies the same rule as BabyPenguin.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
fun f() -> i32 { return 7000000000; }
initial {
    println(cast<string>(f()));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
