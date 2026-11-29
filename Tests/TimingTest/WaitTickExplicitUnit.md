# WaitTickExplicitUnit
## Description
NEGATIVE test — the removal itself is the contract. `wait <n> tick;` (the long timer-wait form with an explicit `tick` unit) is NOT a broken feature: the scheduler design M0 (decision of 2026-09-29) deliberately DELETED it — docs/zh/wip/concurrent_scheduler.md: "两个已删除的写法（M0 已落地）：`wait n tick;`（带 `tick` 的长写法——语法产生式已删，只留 `wait n;`）". The only timer wait is the short form `wait n;` (TimingTest/WaitIntShortForm). Every compiler must REJECT the long form at COMPILE time: non-zero exit, no executable, and a diagnostic containing the shared sentence `wait n tick; long form was removed` followed by the rewrite advice (`write wait n;`). `tick` itself is an ordinary identifier again (TimingTest/TickIsPlainIdentifier).

History — this file used to be a wrong-headed red sentinel: it was added during the M5 mutability audit asserting that the long form must RUN, which contradicts the M0 decision, so the assertion is corrected here. What each compiler did before the fix:
- EmperorPenguin (pass2/pass3): SILENTLY ACCEPTED the removed syntax and emitted malformed IR. Root cause: the parser's wait arm (the `TokenType.Wait` branch of parse_postfixExpression in EmperorPenguin/src/ast/Parser.penguin) read the operand and never looked past it, and `tick` was still a lexer keyword — so `wait 10 tick;` parsed as `wait 10` followed by an assignment whose right-hand side fell into the parser's EMPTY-expression fallback. The emitter exited 0 and wrote a malformed `add i64 0, ` (empty operand); only the clang link failed. The arm now reports E_PARSE at the stray `tick` (and `tick` is no longer a keyword).
- BabyPenguin: already failed to parse (the grammar has no arm for it on purpose — a `'tick'` grammar literal would become an implicit token ahead of Identifier, i.e. a reserved word), but only with ANTLR's generic "no viable alternative at input 'wait 10 tick'". The parser's syntax-error listener now recognizes the shape and reports the same removal sentence as E_PARSE.

This test must stay a compile failure forever (like WaitChangeRemoved / WaitConditionRemoved).
## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    wait 10 tick;
    println("ok-tick");
}
```

## Compile
Args: `--enable-coroutine`
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: CONTAINS `wait n tick; long form was removed (concurrency redesign M0): only the short form exists - write wait n;`
