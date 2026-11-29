# MixedFloatIntArithmetic

## Description
Arithmetic may mix a floating operand with an integer operand in either order; the expression is
evaluated at the float type (`f64` winning over `f32`) and the integer side is converted with
`sitofp` (signed source) or `uitofp` (unsigned source). Covers `f64 + 1`, `1 + f64`, `f64 - 1`,
`2 * f64`, `f64 / 2`, the same shapes on `f32`, an integer returned from an `f64` function, and an
integer assigned to a mutable `f64`. Expected output mirrors BabyPenguin (the reference
implementation): `2.5`, `2.5`, `0.5`, `3`, `0.75`, `3.5`, `3.5`, `5`, `1`, `2`.

The bound layer promotes a mixed int/float binary expression to the float operand's type (so
`1 + f` is a double, not an int — `let x : i32 = 1 + f` is a type error, matching BabyPenguin), and
the LLVM layer's `coerce_numeric` (`EmperorPenguin/src/llvm/LLVMValues.penguin`) converts each
operand from its own IR type. Before this round `f + 1` emitted `trunc i32 ... to double` and
`1 + f` was typed as an integer add of the double operand, both rejected by clang.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
fun one() -> f64 { return 1; }
initial {
    let f : f64 = 1.5;
    println(cast<string>(f + 1));
    println(cast<string>(1 + f));
    println(cast<string>(f - 1));
    println(cast<string>(2 * f));
    println(cast<string>(f / 2));
    let g : f32 = 2.5;
    println(cast<string>(g + 1));
    println(cast<string>(1 + g));
    println(cast<string>(g * 2));
    println(cast<string>(one()));
    let h : mut f64 = 0.0;
    h = 2;
    println(cast<string>(h));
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
ExpectedStdout: EQUALS `2.5
2.5
0.5
3
0.75
3.5
3.5
5
1
2
`
ExpectedStderr: DISCARD
