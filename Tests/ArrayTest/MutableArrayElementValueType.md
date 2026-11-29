# MutableArrayElementValueType
## Description
`array<mut i64>` is a legal type, but VALUE-type elements keep copy semantics:
`at` yields a copy even through the mutable element view, so mutating the copy
does not change the array; the write must go back through `set` (which still
needs a `mut array<...>` CONTAINER view — M1's model is unchanged).
`array<!mut i64>` is the explicit spelling of the default immutable element
view: it is the same type as `array<i64>` and accepts an
`array<mut i64>` value by dropping element mutability.
The bare `create_array(2, 0)` call also takes the element mutability from the
annotated target (`mut array<mut i64>`), mirroring the element-type inference.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let a : mut array<mut i64> = create_array<mut i64>(2, 0);
    a.set(0, 5);
    println(cast<string>(a.at(0).some));
    let c : mut i64 = a.at(0).some;
    c = 42;
    println(cast<string>(a.at(0).some));
    let b : array<!mut i64> = a;
    println(cast<string>(b.at(0).some));
    let d : mut array<mut i64> = create_array(2, 0);
    d.set(0, 6);
    println(cast<string>(d.at(0).some));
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
ExpectedStdout: EQUALS `5
5
5
6
`
ExpectedStderr: DISCARD
