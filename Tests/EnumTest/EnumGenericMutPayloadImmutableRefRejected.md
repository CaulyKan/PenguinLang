# EnumGenericMutPayloadImmutableRefRejected

## Description
The same store-site rule applies to a GENERIC payload (`some: T`), where the view comes from the
type argument: `Option<mut RFoo>` is a mutable payload, so constructing it from an immutable
`RFoo` binding must be rejected with `E_MUTABILITY` (F2d-b). Both compilers substitute the type
argument into the specialized variant's payload type before the check, so the rejection is driven
by the real instantiated type, not the template parameter. `RFoo` is a reference class (its
`tag: string` field keeps it from being classified as a value class).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo { v: i32 = 0; tag: string = ""; fun setVal(mut this, x: i32) { this.v = x; } }
initial {
    let f : RFoo = new RFoo();
    let o : mut Option<mut RFoo> = new Option<mut RFoo>.some(f);
    if (let g := o.some) { g.setVal(99); }
    println(cast<string>(f.v));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
