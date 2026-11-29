# MutableArraySetStillNeedsMutContainer
## Description
Element mutability does NOT relax structural writes: `set`/`fill` replace a
slot, which is a container mutation, so they still require a `mut array<...>`
CONTAINER view (M1's model). Here the element view is mutable
(`array<mut i64>`) while the binding is an immutable container
(`let a : array<mut i64>`), and `a.set(0, 5)` must be rejected at compile
time. The fix is `let a : mut array<mut i64>`.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let a : array<mut i64> = create_array<mut i64>(2, 0);
    a.set(0, 5);
    println(cast<string>(a.at(0).some));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
