# ArraySetThroughDerivedReceiverRejected

## Description
`set` on a native array needs a MUTABLE array view. The row read out of `grid` (`grid.at(0).some`)
has the element type of the outer array — bare `array<i32>`, immutable by default — so writing
through it must be rejected, exactly like calling a `mut this` method on an immutable receiver.

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, green on BabyPenguin — captured
2026-11-24 during the mutability follow-up round; pre-existing since the array default flipped to
immutable). BabyPenguin rejects with `Cannot call 'set' on an immutable array binding`; EmperorPenguin
compiles it and prints 42. Root cause: EmperorPenguin's array member-call rewrite
(EmperorPenguin/src/bound/SemanticBindExprCall.penguin) checks `set`/`iter_mut` only when the
receiver is a plain identifier binding, so a derived receiver is never checked. Should turn green
once the check is type-based.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let inner : mut array<i32> = create_array(2, 0);
    let grid : mut array<array<i32>> = create_array(2, inner);
    grid.at(0).some.set(1, 42);
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
