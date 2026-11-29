# LargeIntegerLiteralFallsBackToI64

## Description
An unannotated integer literal that does not fit `i32` falls back to `i64` by value: `let x = 7000000000;` compiles and prints the exact value. A value that needs the full `u64` range (`18446744073709551615`) also binds (`u64`) and the program still compiles and runs; a value above `u64` is a compile error instead of silently becoming a float. `let x : i32 = 7000000000;` stays rejected — the annotated slot judges the literal by value (`Tests/TypeTest/OutOfRangeLiteralRejected.md` pins that).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let x = 7000000000;
    println(x);
    let y = 9223372036854775807;
    println(y);
    let big = 18446744073709551615;
    println("u64-fallback-ok");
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
ExpectedStdout: EQUALS `7000000000
9223372036854775807
u64-fallback-ok
`
ExpectedStderr: DISCARD
