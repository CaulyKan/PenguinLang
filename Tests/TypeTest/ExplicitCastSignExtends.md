# ExplicitCastSignExtends

## Description
An explicit `cast` from a narrower signed integer to a wider one preserves the value: -3 cast from
`i8` to `i64` is -3, -300 from `i16` is -300, -1 from `i32` is -1. Prints `-3`, `-300`, `-1`.

FIXED on both compilers (2026-11-27, with the F2i integer-literal work; still fixed after the F2e
numeric round renamed the helper): EmperorPenguin's numeric conversion now knows the source's
signedness (`coerce_numeric` — sext for a signed source, zext for an unsigned one, trunc when
narrowing), so an explicit cast preserves the value. It used to print `253`, `65236`, `4294967295`
because the cast op was chosen from the LLVM type width alone. SignedWideningSignExtends.md covers
the implicit-widening shapes (assignment, `let`, and field write), all fixed by the same helper.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3


## Test Code
```
initial {
    let w : i8 = -3;
    println(cast<string>(cast<i64>(w)));
    let v : i16 = -300;
    println(cast<string>(cast<i64>(v)));
    let y : i32 = -1;
    println(cast<string>(cast<i64>(y)));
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
ExpectedStdout: EQUALS `-3
-300
-1
`
ExpectedStderr: DISCARD
