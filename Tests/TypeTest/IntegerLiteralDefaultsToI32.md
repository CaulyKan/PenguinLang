# IntegerLiteralDefaultsToI32

## Description
An unannotated integer literal defaults to `i32`: `let mut a = 5;` makes `a` an `i32`, so a later assignment of `300` is legal (before this rule BabyPenguin typed `5` as the narrowest holding type, `u8`, and the same program failed to compile with `Cant assign type '!mut u16' to type 'mut u8'`).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let mut a = 5;
    a = 300;
    println(a);
    let mut b = 1;
    b = b + 1;
    println(b);
    println(0 - 1);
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
ExpectedStdout: EQUALS `300
2
-1
`
ExpectedStderr: DISCARD
