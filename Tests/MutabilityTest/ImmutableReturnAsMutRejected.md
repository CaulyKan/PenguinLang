# ImmutableReturnAsMutRejected
## Description
F7, return site: the declared return type is the store slot. A function that
declares `-> mut RFoo` promises the caller a writable view; returning the
parameter `a` (an immutable `RFoo` view) would hand out a writable view of an
object the callee only sees read-only. Rejected with E_MUTABILITY — the return
value obeys the same store rule as a `let` initializer / assignment.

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

fun leak(a: RFoo) -> mut RFoo {
    return a;
}

initial {
    let x : RFoo = new RFoo();
    let y : mut RFoo = leak(x);
    y.v = 1;
    println(cast<string>(y.v));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
