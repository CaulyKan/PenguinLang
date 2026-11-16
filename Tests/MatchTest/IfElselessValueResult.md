# IfElselessValueResult
## Description
Locks in the fix for the else-less VALUE-if IR defect found while fixing the match value-type-result sentinel (MatchValueTypeResult) — the same root cause, reached WITHOUT match: a hand-written `if (c) { e }` in value position. On EmperorPenguin the if binds to its then-branch type, but lower_if_expr emitted the result register with a single definition inside the then block while the cond-false edge branched straight to the merge block, so the emitted `.ll` failed clang verification with "Instruction does not dominate all uses!" (link exit 1) — the module could never build. Now lower_if_expr writes a defensive zero into the result register before the branch (the lower_try_bind pattern), so the register is alloca-backed and the fall-through reads the zero-initialized slot: the else-less if evaluates to its then value on the true path and the type's zero default on the false path (0 for numerics, the string literal "null" for strings — the same defensive-zero spelling lower_try_bind uses for reference-typed pattern variables). Note BabyPenguin (the reference) REJECTS this shape at compile time (an else-less if is void there, so `return if (c) { 5 };` is E_TYPE_MISMATCH "Cant assign ... to void") — it is therefore not in Apply To; aligning the two binders on whether an else-less if may appear in value position is a separate spec question, this test only pins EmperorPenguin's emitted-code validity.

## Apply To
* EmperorPenguin Pass1
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
fun f(c: bool) -> i64 {
    return if (c) { 5 };
}
fun g(s: string) -> string {
    return if (s == "x") { "then" };
}
initial {
    println(cast<string>(f(true)));
    println(cast<string>(f(false)));
    println(g("x"));
    println(g("y"));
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
0
then
null
`
ExpectedStderr: DISCARD
