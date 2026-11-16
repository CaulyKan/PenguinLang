# MatchValueTypeResult
## Description
A match expression over an ENUM scrutinee whose arms are variant patterns (payload or not) and whose RESULT is a VALUE TYPE (i64/bool/double/u32...). This was the m7 red sentinel for the else-less-value-if IR defect: the binding-time rewrite (EmperorPenguin/src/bound/SemanticBindExprMatch.penguin) leaves the terminal else ABSENT (an else-less if binds to its then-branch type), and lower_if_expr emitted the result register with a single def inside the then block while the cond-false edge jumped straight to merge — clang rejected the module with "Instruction does not dominate all uses!". Fixed in EmperorPenguin/src/ir/IRGenerator.penguin: the else-less VALUE-if path now writes a defensive zero into the result register before the branch (the lower_try_bind pattern), making scan_mutable_regs back it with an entry alloca so both paths read a defined slot; the exhaustiveness-unreachable fall-through reads the zero. String/reference-typed results (MatchEnumExhaustive), literal-arm matches over primitive scrutinees (tinyriscv Asm.penguin reg_num) and statement-position matches (MatchStatementPosition) were never affected. Verified on BabyPenguin, BabyPenguin CS, Pass1 (same-source emitter), Pass2, Pass3.

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
enum Color { red; green; blue; }
fun code(c: Color) -> i64 {
    return match (c) {
        red   => 1;
        green => 2;
        blue  => 3;
    };
}
fun flag(c: Color) -> bool {
    return match (c) {
        red | green => false;
        blue        => true;
    };
}
initial {
    println(cast<string>(code(new Color.green())));
    println(cast<string>(code(new Color.red())));
    println(cast<string>(code(new Color.blue())));
    println(cast<string>(flag(new Color.blue())));
    println(cast<string>(flag(new Color.red())));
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
ExpectedStdout: EQUALS `2
1
3
true
false
`
ExpectedStderr: DISCARD
