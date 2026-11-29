# IsQualifiedGenericType

## Description
A type test against a generic instantiation spelled with its namespace must match an object of exactly that type: `lv is _utils.List<i64>` is true for an `_utils.List<i64>`. Prints `is-list-i64=true`.

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin — captured 2026-11-25; pre-existing). EmperorPenguin prints `is-list-i64=false`: the test never matches when the type name carries a namespace prefix and type arguments (the unqualified form `b is Box<i64>` works). Should turn green once the type test resolves a qualified generic type to the same type as the operand.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let lv : _utils.List<i64> = new _utils.List<i64>();
    let r : bool = lv is _utils.List<i64>;
    println("is-list-i64=" + cast<string>(r));
}
```

## Compile
Args: `${PENGUIN_ROOT}/EmperorPenguin/src/utils.penguin`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `is-list-i64=true
`
ExpectedStderr: DISCARD
