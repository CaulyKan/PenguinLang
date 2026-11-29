# IntegerLiteralBeyondU64Rejected

## Description
An unannotated integer literal that fits none of `i32`, `i64`, `u64` is a compile error. Before this rule BabyPenguin re-read such a digit-only literal as a FLOAT (the probe printed `2E+19`) and EmperorPenguin bound it as `i64` and let the IR layer truncate it (`1553255926290448384`); both now reject the program at bind time.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let x = 20000000000000000000;
    println(x);
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
