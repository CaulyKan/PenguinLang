# MetaCallLibGenerics
## Description
Milestone R4 test: Build 1 ships `std.Vector<i64>` inside `mlib_gen.penguin-lib` (from `vector.penguin`). Build 2's `#fun` uses BOTH the shipped `std.Vector<i64>` (declared-not-defined, executing from the `.so`) AND a newly monomorphized `std.Vector<string>` (specialized locally in unit B from the lib's verbatim template source) at compile time. Pass3-only (dynlib + meta JIT).

## Apply To
* EmperorPenguin Pass3

## Test Code
```
fun __force_gen_exports() {
    let _v = new std.Vector<i64>();
}
```
## Build 1
Kind: lib
Name: mlib_gen.penguin-lib
Args: `EmperorPenguin/std/penguin/vector.penguin`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Test Code
```
#fun compute_vec_summary() -> string {
    let nums: mut std.Vector<i64> = new std.Vector<i64>();
    nums.push(10);
    nums.push(20);
    nums.push(12);
    let sum: mut i64 = 0;
    let i: mut u64 = 0;
    while (i < nums.size()) {
        sum = sum + nums.at(i).some;
        i = i + 1;
    }

    let words: mut std.Vector<string> = new std.Vector<string>();
    words.push("alpha");
    words.push("beta");
    return "sum=" + cast<string>(sum) + "|words=" + words.at(0).some + "+" + words.at(1).some;
}

initial {
    println(#compute_vec_summary());
}
```
## Build 2
Args: `--lib ${WORKDIR}/mlib_gen.penguin-lib`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `sum=42|words=alpha+beta
`
ExpectedStderr: DISCARD
