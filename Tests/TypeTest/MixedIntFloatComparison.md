# MixedIntFloatComparison

## Description
Comparisons between different numeric types are evaluated at a common promoted type: any `double`
wins, else any `float`, else the wider integer (left wins ties). Each operand is converted from its
own IR type, so a signed integer widening sign-extends (`sitofp` when crossing into float) instead
of zero-extending. Covers `f64 > 1`, `1 < f64`, `f64 == 1.5`, `f64 != 1`, `double > negative i32`,
`i32 < double`, and mixed-width integer comparisons in both directions
(`i64 0 > i32 -1` is true, `i64 0 < i32 -1` is false). Expected output mirrors BabyPenguin:
`gt`, `lt`, `eq`, `ne1`, `dgt`, `ilt`, `zero-gt-neg`, `zero-ge-neg`.

Before this round the comparison branch coerced both sides to the LEFT operand's LLVM type with
`coerce_operand` (zext/trunc only), which emitted illegal casts for int/float pairs and zero-extended
a negative right operand in mixed-width integer comparisons (turning `0 > -1i32` into
`0 > 4294967295`, i.e. false).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let f : f64 = 1.5;
    if (f > 1) { println("gt"); } else { println("le"); }
    if (1 < f) { println("lt"); } else { println("ge"); }
    if (f == 1.5) { println("eq"); } else { println("ne"); }
    if (f != 1) { println("ne1"); } else { println("eq1"); }
    let i : i32 = -1;
    let d : f64 = 0.0;
    if (d > i) { println("dgt"); } else { println("dle"); }
    if (i < d) { println("ilt"); } else { println("ige"); }
    let zero : i64 = 0;
    let neg : i32 = -1;
    if (zero > neg) { println("zero-gt-neg"); } else { println("zero-le-neg"); }
    if (zero < neg) { println("zero-lt-neg"); } else { println("zero-ge-neg"); }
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
ExpectedStdout: EQUALS `gt
lt
eq
ne1
dgt
ilt
zero-gt-neg
zero-ge-neg
`
ExpectedStderr: DISCARD
