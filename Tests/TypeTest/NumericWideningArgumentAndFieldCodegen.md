# NumericWideningArgumentAndFieldCodegen

## Description
A numeric widening is implicit in argument position and in a field write: an `i8` passed to an
`i16` parameter, an `i32` to a `double`, an `f32` to a `double`; and an `i32` stored into a `double`
field, an `f32` into a `double` field. All five compile on BabyPenguin and print `-3`, `-1`,
`1.5`, `-1`, `1.5`.

FIXED on both compilers (2026-11-27, F2e numeric-conversion round): every position converts through
the shared `coerce_numeric` helper (`EmperorPenguin/src/llvm/LLVMValues.penguin`) — call arguments
via `coerce_arg`, field writes via `emit_wrmbr`. int→int is sign-aware, int→float emits
`sitofp`/`uitofp` (signed source → `sitofp`), float→float emits `fpext`/`fptrunc`. Before this it
failed at LINK on all five (the argument crossed the ABI at the source type, and the field-write
casts were invalid `zext`/`trunc` between int and double).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class D {
    y: mut double = 0.0;
}
fun g16(x: i16) -> i16 { return x; }
fun dbl(x: double) -> double { return x; }
initial {
    let w : i8 = -3;
    println(cast<string>(g16(w)));
    let i : i32 = -1;
    let f : float = 1.5;
    println(cast<string>(dbl(i)));
    println(cast<string>(dbl(f)));
    let d : mut D = new D();
    d.y = i;
    println(cast<string>(d.y));
    d.y = f;
    println(cast<string>(d.y));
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
-1
1.5
-1
1.5
`
ExpectedStderr: DISCARD
