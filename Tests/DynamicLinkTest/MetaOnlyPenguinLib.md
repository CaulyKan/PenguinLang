# MetaOnlyPenguinLib
## Description
Milestone R5 test: `--meta-lib` loads a compile-time-only `.penguin-lib` (`codegen.penguin-lib`) into unit B (`#fun` JIT) WITHOUT linking it into the final executable (no `--lib`). The `#fun` calls exported functions from `codegen` to compute constants baked into the binary. Pass3-only (dynlib + meta JIT).

## Apply To
* EmperorPenguin Pass3

## Test Code
```
namespace codegen {
    export fun magic_number(seed: i64) -> i64 {
        return seed * 100 + 42;
    }

    export fun banner(tag: string) -> string {
        return "[" + tag + ":baked]";
    }
}
```
## Build 1
Kind: lib
Name: codegen.penguin-lib
Args: ``
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Test Code
```
#fun baked_magic() -> i64 {
    return codegen.magic_number(7);
}

#fun baked_banner() -> string {
    return codegen.banner("R5");
}

initial {
    println("magic=" + cast<string>(#baked_magic()));
    println("banner=" + #baked_banner());
}
```
## Build 2
Args: `--meta-lib ${WORKDIR}/codegen.penguin-lib`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `magic=742
banner=[R5:baked]
`
ExpectedStderr: DISCARD
