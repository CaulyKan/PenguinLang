# MetaCallNativeLibm
## Description
Milestone R5 test: user `extern fun floor(x: double) -> double;` declared in the same `.penguin` file is auto-collected into `<meta_user_externs>` for unit B, and `--meta-lib libm.so.6` loads `libm` into the JIT session so `#fun` can call `floor` at compile time without linking `libm` into the final executable. Pass3-only.

## Apply To
* EmperorPenguin Pass3

## Test Code
```
extern fun floor(x: double) -> double;

#fun baked_floor(x: double) -> i64 {
    return cast<i64>(floor(x));
}

#fun baked_floor_neg(x: double) -> i64 {
    return cast<i64>(floor(0.0 - x));
}

initial {
    println("f1=" + cast<string>(#baked_floor(3.9)));
    println("f2=" + cast<string>(#baked_floor_neg(3.1)));
}
```
## Compile
Args: `--meta-lib libm.so.6`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `f1=3
f2=-4
`
ExpectedStderr: DISCARD
