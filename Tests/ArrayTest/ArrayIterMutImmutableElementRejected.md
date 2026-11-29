# ArrayIterMutImmutableElementRejected
## Description
R1/R4 (F3-B): array `iter_mut()` is gated on the ELEMENT type, not the array view. `array<RFoo>` holds
immutable element views over a reference class, so `a.iter_mut()` must be rejected with E_TYPE_MISMATCH.
The array binding is `mut` on purpose: a mutable container alone must not make `iter_mut` callable.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo { val: mut i64 = 0; tag: string = ""; fun new(mut this, v: i64) { this.val = v; } fun getVal(this) -> i64 { return this.val; } }
initial {
    let a : mut array<RFoo> = create_array<RFoo>(1, new RFoo(1));
    let it = a.iter_mut();
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: CONTAINS `iter_mut requires a mutable element type`
