# IterMutOnImmutableBindingAccepted
## Description
R1 + R4 (F3-B): `iter_mut()` on `_utils.List<mut RFoo>` is legal even when the LIST BINDING is immutable —
the call is judged on the ELEMENT type, and `List.iter_mut` takes a read-only receiver (`this`). The
immutable alias `l` iterates with `iter_mut()` and writes through the mutable element views, so the
value read back is the mutated one.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo { val: mut i64 = 0; tag: string = ""; fun new(mut this, v: i64) { this.val = v; } fun getVal(this) -> i64 { return this.val; } fun setVal(mut this, v: i64) { this.val = v; } }
initial {
    let lf : mut _utils.List<mut RFoo> = new _utils.List<mut RFoo>();
    lf.push(new RFoo(1));
    let l : _utils.List<mut RFoo> = lf;
    for (let x : mut RFoo in l.iter_mut()) {
        x.setVal(9);
    }
    for (let x : RFoo in l) {
        print(cast<string>(x.getVal()));
    }
}
```

## Compile
Args: `${PENGUIN_ROOT}/EmperorPenguin/src/utils.penguin`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `9`
ExpectedStderr: DISCARD
