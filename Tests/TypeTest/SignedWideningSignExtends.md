# SignedWideningSignExtends

## Description
Widening a SIGNED integer to a wider type preserves the value: `-1` widened from `i32` to `i64`
is still `-1`, not `4294967295`; `-3` widened from `i8` to `i16` is still `-3`, not `253`. Covers
the three shapes that widen implicitly — an assignment statement, a `let` with an annotation, and
a field write. Prints `-1`, `-3`, `-1`.

FIXED on both compilers (2026-11-27, F2e numeric-conversion round): all three shapes now convert
through the shared `coerce_numeric` helper (`EmperorPenguin/src/llvm/LLVMValues.penguin`), which
chooses sext/zext/trunc from the SOURCE IR type — the only place the signed/unsigned distinction
survives (LLVM type names cannot tell u8 from i8). The assignment and `let` shapes were fixed by the
earlier `coerce_int` work; this round moved the field write (`emit_wrmbr`) onto the same helper, so
`c.x = y` no longer zero-extends. It used to print `4294967295` for the field (and `253` for the
`i8`→`i16` widening before `coerce_int`).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class C {
    x: mut i64 = 0;
}
initial {
    let y : i32 = -1;
    let a : mut i64 = 0;
    a = y;
    println(cast<string>(a));
    let w : i8 = -3;
    let r : i16 = w;
    println(cast<string>(r));
    let c : mut C = new C();
    c.x = y;
    println(cast<string>(c.x));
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
ExpectedStdout: EQUALS `-1
-3
-1
`
ExpectedStderr: DISCARD
