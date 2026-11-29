# CreateArrayMutElementImmutableRejected
## Description
F3-A/F7: the `fill` argument of `create_array<mut RFoo>(len, fill)` is an
ordinary argument and obeys the immut -> mut rule (the old F3-A value-slot
exemption is gone). An immutable `RFoo` binding cannot seed an
`array<mut RFoo>`: every element would hold a writable view of a value the
source exposes read-only. Rejected at compile time. `array<mut i64>` is
unaffected (deep value type — see ArrayMutValueTypeFillAccepted).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo {
    impl IReferenceType;
    v: mut i64 = 0;
}

initial {
    let a : RFoo = new RFoo();
    let arr : mut array<mut RFoo> = create_array<mut RFoo>(2, a);
    println(cast<string>(arr.at(0).some.v));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
