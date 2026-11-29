# ImmutableMemberReadToMutSlotRejected
## Description
F7: a MEMBER read through an IMMUTABLE base is an immutable view, even though
the field itself is declared with the unflavored (Auto) type. `h` is an
immutable `Holder` binding; `h.f` is therefore a read-only view of the shared
RFoo object, and storing it into `let b : mut RFoo` would hand out a writable
view of an object the source holds read-only. Rejected with E_MUTABILITY.
(EmperorPenguin derives the member view in bind_member_access; BabyPenguin's
SourceViewMutability resolves the same proxy view for Auto members.)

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

class Holder {
    impl IReferenceType;
    f: RFoo = new RFoo();
}

initial {
    let h : Holder = new Holder();
    let b : mut RFoo = h.f;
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
