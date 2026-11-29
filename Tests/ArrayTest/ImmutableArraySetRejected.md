# ImmutableArraySetRejected
## Description
`set(i, v)` on a bare `array<i32>` binding (immutable by default since the native-array default-mutability fix) must be REJECTED at compile time — writing through an immutable array reference is a mutability violation, the same rule as on an explicit `!mut array<T>` binding. The writer needs `let a : mut array<i32>`.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let a : array<i32> = create_array(2, 1);
    a.set(0, 9);
    println("wrote=" + cast<string>(a.at(0).some));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
