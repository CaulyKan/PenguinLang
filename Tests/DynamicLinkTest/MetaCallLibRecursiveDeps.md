# MetaCallLibRecursiveDeps
## Description
Milestone R4 test: 3-stage recursive dependency chain executed inside `#fun` at compile time. Build 1 produces `mstd.penguin-lib` shipping `std.Vector<i64>`; Build 2 produces `mmid.penguin-lib` built with `--lib mstd.penguin-lib` exporting `mmid.sum_with_extra(a, b)` that internally uses `std.Vector<i64>` from `mstd`; Build 3 links ONLY `--lib mmid.penguin-lib` and invokes `mmid.sum_with_extra` inside `#fun` (verifying `MetaSession` loads `mstd` before `mmid` in deps-first order with `RTLD_GLOBAL`). Pass3-only (dynlib + meta JIT).

## Apply To
* EmperorPenguin Pass3

## Test Code
```
fun __force_mstd_exports() {
    let _v = new std.Vector<i64>();
}
```
## Build 1
Kind: lib
Name: mstd.penguin-lib
Args: `EmperorPenguin/std/penguin/vector.penguin`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Test Code
```
namespace mmid {
    export fun sum_with_extra(a: i64, b: i64) -> i64 {
        let mut v = new std.Vector<i64>();
        v.push(a);
        v.push(b);
        v.push(100);
        let total: mut i64 = 0;
        let i: mut u64 = 0;
        while (i < v.size()) {
            total = total + v.at(i).some;
            i = i + 1;
        }
        return total;
    }
}
```
## Build 2
Kind: lib
Name: mmid.penguin-lib
Args: `--lib ${WORKDIR}/mstd.penguin-lib`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Test Code
```
#fun compute_recursive() -> i64 {
    return mmid.sum_with_extra(7, 8);
}

initial {
    println("total=" + cast<string>(#compute_recursive()));
}
```
## Build 3
Args: `--lib ${WORKDIR}/mmid.penguin-lib`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `total=115
`
ExpectedStderr: DISCARD
