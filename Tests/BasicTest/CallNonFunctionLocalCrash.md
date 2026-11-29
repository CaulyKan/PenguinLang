# CallNonFunctionLocalCrash
## Description
PARKED RED SENTINEL (known-broken on both compilers; skip-parked so it is a steady SKIP instead of a steady FAIL — delete the `## Skip` section to make it a live sentinel). Found while writing TimingTest/TickIsPlainIdentifier (2026-11-24); unrelated to that batch, nothing there fixes or breaks it.

Calling a value that is not a function must be an ordinary COMPILE error — both error-code sets carry `E_CALL_NOT_FUNCTION` ("Called something not function") — never a compiler crash. Minimal repro: a local `i64` called like a function (`x(1)`).
- BabyPenguin: throws an unhandled `System.InvalidOperationException: Sequence contains no elements` and dies with exit 134 plus a .NET stack trace. Root cause: `ICodeContainer.ResolveExpressionType`, the `FunctionCallExpression` arm (BabyPenguin/SemanticInterface/ICodeContainer.cs, `funcType.GenericArguments.First()`) runs on the integer type, which has no generic arguments. This is the same crash signature BasicTest/LetShadowedFreeFunctionInInitializer pinned and fixed on 2026-11-05 (O6-E) — that fix only covers the `let`-initializer exclusion window; after the declaration completes the name still resolves to the non-function local and calls on it still crash (a free function shadowed by a later same-named local hits it too: `fun foo(a: i64) -> i64 {...}` then `let foo: i64 = 3; foo(1);`).
- EmperorPenguin (pass2/pass3): exits 1, but with `error[E_INTERNAL]: Function call has no callee symbol [...]` raised from the IR generator (EmperorPenguin/src/ir/IRGenerator.penguin) — an internal-error code for a user type error; the binder should reject the callee with E_CALL_NOT_FUNCTION before IR.

Correct intended behavior (asserted below, checked the moment the skip is removed): exit code 1 and a diagnostic naming E_CALL_NOT_FUNCTION. Should turn green on both compilers once the call binder rejects non-function callees cleanly.

## Apply To
* BabyPenguin
* EmperorPenguin Pass3

## Skip
Known-broken on both compilers (see ## Description): BabyPenguin crashes (exit 134), EmperorPenguin reports E_INTERNAL. Skip-parked so it is a steady SKIP rather than a steady FAIL; remove this section to make it a live red sentinel.

## Test Code
```
initial {
    let x : i64 = 3;
    println(cast<string>(x(1)));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: 1
ExpectedStdout: DISCARD
ExpectedStderr: CONTAINS `E_CALL_NOT_FUNCTION`
