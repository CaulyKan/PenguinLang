# MetaCallLibFunction
## Description
Milestone R4 test: a `.penguin-lib` exports plain `i64` and `string` functions (`mlib_fn.add_scaled`, `mlib_fn.greet`). The consumer compiles with `--lib ${WORKDIR}/mlib_fn.penguin-lib` and calls those exported functions inside `#fun` at compile time, splicing the computed values into the final executable. Pass3-only (dynlib + meta JIT).

## Apply To
* EmperorPenguin Pass3

## Test Code
```
namespace mlib_fn {
    export fun add_scaled(a: i64, b: i64) -> i64 {
        return a * 10 + b;
    }

    export fun greet(who: string) -> string {
        return "hello," + who + "!";
    }
}
```
## Build 1
Kind: lib
Name: mlib_fn.penguin-lib
Args: ``
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Test Code
```
#fun compute_num() -> i64 {
    return mlib_fn.add_scaled(4, 2);
}

#fun compute_msg() -> string {
    return mlib_fn.greet("penguin");
}

initial {
    println("num=" + cast<string>(#compute_num()));
    println("msg=" + #compute_msg());
}
```
## Build 2
Args: `--lib ${WORKDIR}/mlib_fn.penguin-lib`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `num=42
msg=hello,penguin!
`
ExpectedStderr: DISCARD
