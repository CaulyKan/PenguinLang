# MutableMemberReadToMutSlotAccepted
## Description
F7, the accepted direction of the member-read case: the SAME Auto field read
through a MUTABLE base (`hm : mut Holder`) is a mutable view, so storing it into
a `mut RFoo` slot is legal. Together with ImmutableMemberReadToMutSlotRejected
this pins that the rule keys on the BASE's view, not on the field's declared
type or the binding symbol.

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
    let hm : mut Holder = new Holder();
    let b : mut RFoo = hm.f;
    b.v = 7;
    println(cast<string>(b.v));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `7
`
ExpectedStderr: DISCARD
