# ImmutableVariableAssignToMutSlotRejected
## Description
F7, assignment form: `b = a;` where `b` is a mutable binding whose type is
`mut RFoo` and `a` is an immutable `RFoo` view. The assignment target is a
mutable slot, the source expression is explicitly immutable, and RFoo is a
reference type (not a deep value type) — rejected with E_MUTABILITY. This is
the same rule as the `let`-initializer form (ImmutableVariableToMutSlotRejected),
exercised through the assignment path so a regression in either site is caught.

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
    let mut b = new RFoo();
    b = a;
    println(cast<string>(b.v));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
