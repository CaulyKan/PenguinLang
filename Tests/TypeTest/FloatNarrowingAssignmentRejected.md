# FloatNarrowingAssignmentRejected

## Description
A `double` variable cannot initialize a `float` variable without a cast (the integer WIDENING rule does not cover float narrowing). BabyPenguin rejects with `Cant assign type double to type float`. EmperorPenguin accepts it.

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin — captured 2026-11-25; pre-existing). EmperorPenguin has no type/range check at this position (it binds every numeric literal as i64 and re-types the constant in the destination register without asking whether it fits), so the program compiles and runs with a wrong value. Should turn green once EmperorPenguin applies the same rule as BabyPenguin.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let a : f64 = 1.5;
    let x : f32 = a;
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
