# IsQualifiedGenericClassTypeArgument

## Description
A type test against a qualified generic instantiation whose type argument is a class (with or without a `mut` prefix) must parse and evaluate. The object behind `lf` is a `_utils.List<mut RFoo>` (it was only assigned to an immutable-element view), so `lf is _utils.List<RFoo>` is false and `lf is _utils.List<mut RFoo>` is true — the test asks for the object's own type. Prints `is List<mut RFoo>`.

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin — captured 2026-11-25; pre-existing). EmperorPenguin fails to compile the program with an internal error: `E_INTERNAL: Invalid advance of token stream at end of input` — the parser mis-consumes the type argument list when it holds a class type. Should turn green once the type test's type argument list is parsed correctly.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo { v: i64 = 0; tag: string = ""; }
initial {
    let lm : mut _utils.List<mut RFoo> = new _utils.List<mut RFoo>();
    let lf : _utils.List<RFoo> = lm;
    if (lf is _utils.List<RFoo>) { println("is List<RFoo>"); }
    if (lf is _utils.List<mut RFoo>) { println("is List<mut RFoo>"); }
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
ExpectedStdout: EQUALS `is List<mut RFoo>
`
ExpectedStderr: DISCARD
