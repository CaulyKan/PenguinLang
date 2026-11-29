# StdHashMapIterMutMutableValueAccepted
## Description
R1 + R4 (F3-B): `std.HashMap<string, mut RFoo>` has a mutable VALUE type, so `iter_mut()` is legal — even
through an immutable map alias (`iter_mut` takes a read-only receiver). The yielded pairs carry a
writable `value` view; writing through it changes the map's entries (the follow-up `iter()` read prints
9). Pass3-only (hashmap.penguin lives in the bootstrap-passed stdlib).

## Apply To
* EmperorPenguin Pass3

## Test Code
```
class RFoo { val: mut i64 = 0; tag: string = ""; fun new(mut this, v: i64) { this.val = v; } fun getVal(this) -> i64 { return this.val; } fun setVal(mut this, v: i64) { this.val = v; } }
initial {
    let mut m = new std.HashMap<string, mut RFoo>();
    m.put("a", new RFoo(1));
    let view : std.HashMap<string, mut RFoo> = m;
    for (let p in view.iter_mut()) {
        p.value.setVal(9);
    }
    for (let p in view.iter()) {
        print(p.key + "=" + cast<string>(p.value.getVal()));
    }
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
ExpectedStdout: EQUALS `a=9`
ExpectedStderr: DISCARD
