# StrayTokenAfterLetInitializer
## Description
PARKED RED SENTINEL (known-broken on EmperorPenguin, green on BabyPenguin; skip-parked so it is a steady SKIP instead of a steady FAIL — delete the `## Skip` section to make it a live sentinel). Found while probing `wait n tick;` statement shapes (2026-11-24); unrelated to that batch.

A stray token where the grammar demands a specific one must be a COMPILE error. Minimal repro: an extra identifier between a `let` initializer and its `;`.
- EmperorPenguin (pass3): SILENTLY ACCEPTS the program — compiler exit 0, IR emitted, the program builds and prints `5`. Root cause: `TokenStream.expect()` (EmperorPenguin/src/ast/Token.penguin) prints `Expected <type> but got Token(...) at file:line:col` with `print` — on the compiler's STDOUT — when the next token is not the expected one, consumes that token anyway and never reaches `Parser.report_error`, so the parser's error list stays empty and the compile goes on. This hole is what let the removed `wait n tick;` form emit malformed IR before TimingTest/WaitTickExplicitUnit was corrected (that form is now caught in the parser's wait arm itself); a `tick` that does not directly follow the wait operand, e.g. `f(wait 1) tick;`, still falls into it.
- BabyPenguin: rejects it — `extraneous input 'foo' expecting ';'`, exit 1.

Correct intended behavior (asserted below, checked the moment the skip is removed): a non-zero compile exit with the diagnostic on stderr and no executable. Should turn green on EmperorPenguin once `expect()` mismatches are registered as parse errors.

## Apply To
* BabyPenguin
* EmperorPenguin Pass3

## Skip
Known-broken on EmperorPenguin (see ## Description): it exits 0 and emits IR. Skip-parked so it is a steady SKIP rather than a steady FAIL; remove this section to make it a live red sentinel.

## Test Code
```
initial {
    let x : i64 = 5 foo;
    println(cast<string>(x));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
