# EnumMutPayloadImmutableRefRejected

## Description
An enum variant payload is a store site like a call boundary (F2d-b): passing an IMMUTABLE
reference-typed value into a payload DECLARED `mut` must be rejected with `E_MUTABILITY` — the enum
value would carry a writable view of an object the caller holds immutably. `b.some.setVal(99)`
would otherwise write through `f` while `f` is an immutable binding. The payload declaration
(`some: mut RFoo`) is the mutable side; `RFoo` is a reference class (its `tag: string` field keeps
it from being classified as a value class, whose copy semantics would make the write harmless).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo { v: i32 = 0; tag: string = ""; fun setVal(mut this, x: i32) { this.v = x; } }
enum Box { some: mut RFoo; none; }
initial {
    let f : RFoo = new RFoo();
    let b : mut Box = new Box.some(f);
    b.some.setVal(99);
    println(cast<string>(f.v));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
