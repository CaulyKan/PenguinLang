# CharLiteralIntoIntegerRejected

## Description
A character literal cannot initialize an integer variable (`let n : i64 = '\''a'\'';`). BabyPenguin rejects; a char becomes an integer only through an explicit cast. EmperorPenguin binds the character literal as its i64 code point and accepts it (prints 97).

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin — captured 2026-11-25; pre-existing). EmperorPenguin has no type/range check at this position (it binds every numeric literal as i64 and re-types the constant in the destination register without asking whether it fits), so the program compiles and runs with a wrong value. Should turn green once EmperorPenguin applies the same rule as BabyPenguin.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let n : i64 = 'a';
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
