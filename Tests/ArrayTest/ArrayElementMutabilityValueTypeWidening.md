# ArrayElementMutabilityValueTypeWidening
## Description
The value-type side of the element-mutability identity rule (F2c): gaining a
mutable element view over a DEEP VALUE-TYPE element is allowed, because a
mutable view of a value element is still a copy and cannot reach a shared
reference object. `array<i64>` assigns to `array<mut i64>`; both spellings
alias the same array object, and `at` reads the same value.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let a : array<i64> = create_array<i64>(2, 7);
    let b : array<mut i64> = a;
    println(cast<string>(a.at(0).some));
    println(cast<string>(b.at(0).some));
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
7
`
ExpectedStderr: DISCARD
