# ArrayMutValueTypeFillAccepted
## Description
F7 deep-value exemption on the array surface: `array<mut i64>` stores a deep
value type, so seeding it with an immutable `i64` binding/literal and writing a
fresh value through `set` are copies — both stay legal. This is the
value-type counterpart of ArrayMutElementSetImmutableRejected /
CreateArrayMutElementImmutableRejected.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let init : i64 = 5;
    let arr : mut array<mut i64> = create_array<mut i64>(2, init);
    arr.set(0, 7);
    println(cast<string>(arr.at(0).some));
    println(cast<string>(arr.at(1).some));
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
5
`
ExpectedStderr: DISCARD
