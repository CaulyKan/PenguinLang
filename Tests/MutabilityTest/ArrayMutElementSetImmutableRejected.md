# ArrayMutElementSetImmutableRejected
## Description
F3-A/F7: the `set(i, v)` VALUE slot of an `array<mut RFoo>` is an ordinary
call argument and obeys the immut -> mut rule (the old F3-A value-slot
exemption is gone). Storing an IMMUTABLE `RFoo` binding into `array<mut RFoo>`
would let the array expose a writable view of an object the source holds
read-only — the call is rejected at compile time. The container being
`mut array<...>` is a separate requirement (ArrayImmutableSetRejected).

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
    let arr : mut array<mut RFoo> = create_array<mut RFoo>(2, new RFoo());
    let a : RFoo = new RFoo();
    arr.set(0, a);
    println(cast<string>(arr.at(0).some.v));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
