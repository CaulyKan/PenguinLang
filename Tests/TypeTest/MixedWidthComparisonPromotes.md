# MixedWidthComparisonPromotes

## Description
Comparisons unify their operands at the WIDER type now that unannotated integer literals are `i32`: a `u64` compared against an `i32` variable, an `i32` loop counter compared against `u64` `array.size()`, and an `i32` against a literal all compile and give the correct answers. (Before this rule BabyPenguin rejected `i32_var < u64_var` — `Incompatible types in expression` — and even the literal-first `1 < u64_var`, because it compared at the first operand's type.)

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let a : array<i64> = create_array(4, 0);
    let mut i = 0;
    while (i < a.size()) {
        i = i + 1;
    }
    println(i);
    let u : u64 = 3;
    let k : i32 = 2;
    if (k < u) { println("i32-lt-u64"); } else { println("NO-i32-lt-u64"); }
    if (0 < u) { println("lit-lt-u64"); } else { println("NO-lit-lt-u64"); }
    if (u > 0) { println("u64-gt-lit"); } else { println("NO-u64-gt-lit"); }
    if (k == 2) { println("i32-eq-lit"); } else { println("NO-i32-eq-lit"); }
    if (0 == k) { println("NO-lit-eq-i32"); } else { println("lit-ne-i32"); }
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
ExpectedStdout: EQUALS `4
i32-lt-u64
lit-lt-u64
u64-gt-lit
i32-eq-lit
lit-ne-i32
`
ExpectedStderr: DISCARD
