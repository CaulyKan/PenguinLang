# StdHashMapIterOnImmutable
## Description
`iter()` is the READ-ONLY iteration path, so it must be callable on an IMMUTABLE `std.HashMap`. Regression test for the F3-C cleanup: `HashMap.iter` used to be `mut this` while its siblings `iter_keys`/`iter_values` were `this`. A mut map is built, then read through an immutable alias (`let view : std.HashMap<string, i64> = m;`) via `view.iter()` (explicit iterator), a direct `for (let p in view)` (for-in desugar calls `iter()` on the immutable binding), and `view.iter_values()`. Output must be byte-exact. Pass3-only (hashmap.penguin is a bootstrap-passed stdlib module).

## Apply To
* EmperorPenguin Pass3

## Test Code
```
initial {
    let mut m = new std.HashMap<string, i64>();
    m.put("a", 1);
    m.put("b", 2);
    m.put("c", 3);
    let view : std.HashMap<string, i64> = m;

    let sum: mut i64 = 0;
    for (let p in view.iter()) { sum = sum + p.value; }
    println("sum=" + cast<string>(sum));

    let entries: mut i64 = 0;
    for (let p in view) { entries = entries + 1; }
    println("entries=" + cast<string>(entries));

    let vsum: mut i64 = 0;
    for (let v in view.iter_values()) { vsum = vsum + v; }
    println("vsum=" + cast<string>(vsum));

    let kcount: mut i64 = 0;
    for (let k in view.iter_keys()) { kcount = kcount + 1; }
    println("kcount=" + cast<string>(kcount));
}
```

## Compile
Args: `EmperorPenguin/std/penguin/hashmap.penguin EmperorPenguin/std/penguin/vector.penguin`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `sum=6
entries=3
vsum=6
kcount=3
`
ExpectedStderr: DISCARD
