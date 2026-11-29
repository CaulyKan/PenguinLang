# GlobalNumericStore

## Description
Numeric values flowing into GLOBAL variables convert to the global's DECLARED type, and a float
global's literal initializer reaches the static slot (`let gd : f64 = 1.5;` reads back 1.5, not 0).
Covers an `f64` global initializer, an integer assigned to an `f64` global (`sitofp`), an `f32`
assigned to an `f64` global (`fpext`), and signed integer widening into an `i64` global (`sext` —
`gi = -2` stays -2). Expected output mirrors BabyPenguin: `1.5`, `2`, `0.5`, `3`, `-2`.

`GLOBAL_STORE` carries no type of its own, so the store site looks the global's declared IR type up
in the emitter's precollect table (`LLVMPlan.build_global_type_table`) and runs `coerce_numeric` from
the value's own IR type. The float-literal initializer is emitted by `LLVMGlobals`'s float branch
(normalizing `3` to `3.0`); previously float globals fell through to `zeroinitializer`.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
let gd : mut f64 = 1.5;
let gi : mut i64 = 0;
initial {
    println(cast<string>(gd));
    gd = 2;
    println(cast<string>(gd));
    let f : float = 0.5;
    gd = f;
    println(cast<string>(gd));
    gi = 3;
    println(cast<string>(gi));
    gi = -2;
    println(cast<string>(gi));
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
ExpectedStdout: EQUALS `1.5
2
0.5
3
-2
`
ExpectedStderr: DISCARD
