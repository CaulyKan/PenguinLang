# MetaCallLibGlobals
## Description
Milestone R4 test: Build 1 builds `mlib_glb.penguin-lib` with a static primitive global (`counter = 7`), a string literal global (`greeting = "hi"`), and a runtime function-call initialized global (`label = make_default()`). Build 2 calls two separate `#fun`s that mutate `counter`, read `greeting` and `label`, allocate garbage and call `__builtin.gc_collect()`, verifying unified global addressing (`external global`), idempotent per-lib initialization (`@__penguin_lib_init_mlib_glb`), state persistence across `#fun` calls, and GC root survival. Pass3-only (dynlib + meta JIT).

## Apply To
* EmperorPenguin Pass3

## Test Code
```
namespace mglb {
    let counter: mut i64 = 7;
    let greeting: mut string = "hi";
    let label: mut string = make_default();

    export fun make_default() -> string {
        return "init-" + "label";
    }

    export fun read_counter() -> i64 { return counter; }
    export fun read_greeting() -> string { return greeting; }
    export fun read_label() -> string { return label; }

    export fun bump(n: i64) -> i64 {
        counter = counter + n;
        return counter;
    }
}
```
## Build 1
Kind: lib
Name: mlib_glb.penguin-lib
Args: ``
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Test Code
```
#fun step_one() -> string {
    let before: string = cast<string>(mglb.read_counter()) + ":" + mglb.read_greeting() + ":" + mglb.read_label();
    let after_bump: i64 = mglb.bump(5);
    let i: mut i64 = 0;
    while (i < 500) {
        let _junk: string = "trash-" + cast<string>(i);
        i = i + 1;
    }
    __builtin.gc_collect();
    return before + "->" + cast<string>(after_bump) + ":" + mglb.read_greeting() + ":" + mglb.read_label();
}

#fun step_two() -> string {
    let after_bump2: i64 = mglb.bump(10);
    let i: mut i64 = 0;
    while (i < 500) {
        let _junk: string = "more-trash-" + cast<string>(i);
        i = i + 1;
    }
    __builtin.gc_collect();
    return cast<string>(after_bump2) + ":" + cast<string>(mglb.read_counter()) + ":" + mglb.read_greeting() + ":" + mglb.read_label();
}

initial {
    println("s1=" + #step_one());
    println("s2=" + #step_two());
}
```
## Build 2
Args: `--lib ${WORKDIR}/mlib_glb.penguin-lib`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `s1=7:hi:init-label->12:hi:init-label
s2=22:22:hi:init-label
`
ExpectedStderr: DISCARD
