# ImmutableVariableToMutSlotRejected
## Description
F7 (store-site mutability, in force on both compilers): binding an immutable
reference VALUE into a `mut T` slot would expose a writable view of an object
the immutable binding exposes read-only. `let a : RFoo = ...; let b : mut RFoo = a;`
must be rejected with E_MUTABILITY at compile time. The store rule covers typed
`let` initializers (not just assignments), so this is a compile failure, never a
runtime surprise. The type-level fix is to declare the source as a `mut`
binding (or a `mut` field/payload, or a producer returning `mut T`), not to
force the view with a cast.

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
    let b : mut RFoo = a;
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
