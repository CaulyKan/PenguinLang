# ImmutableCallResultToMutSlotRejected
## Description
F7: a call result is an immutable value unless the producer declares a mutable
return type. `make()` returns `RFoo` (no `mut`), so
`let b : mut RFoo = make();` would obtain a writable view of an object the
producer handed out read-only — rejected with E_MUTABILITY. The fix at a real
call site is to express the mutable view in the declaration: the producer
returns `-> mut RFoo` (see MutableCallResultToMutSlotAccepted), or the value is
stored through a mutable binding/field/payload type.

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

fun make() -> RFoo {
    return new RFoo();
}

initial {
    let b : mut RFoo = make();
    b.v = 1;
    println(cast<string>(b.v));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
