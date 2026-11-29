# CallBeforeLaterSameNamedLocal

## Description
A local is not in scope until its declaration completes (the rule pinned by
LetShadowedFreeFunctionInInitializer.md). So a call that appears BEFORE a later same-named local
declaration in the same block must resolve to the free FUNCTION: `foo(1)` here calls
`fun foo(a: i64)`, the later `let foo : i64 = 3;` only shadows it afterwards. Prints 2.

RED SENTINEL (known-broken on BabyPenguin, green on EmperorPenguin Pass2/Pass3 — captured
2026-11-24 during F1 acceptance of the mutability follow-up round; pre-existing). BabyPenguin dies
with exit 134: `System.InvalidOperationException: Sequence contains no elements` from
`ICodeContainer.ResolveExpressionType` (the FunctionCallExpression arm reads
`funcType.GenericArguments.First()` on an integer type) — it resolves the earlier call to the LATER
local (whole-block shadowing), gets a non-function callee and crashes instead of reporting. Root
cause is the same unchecked arm as CallNonFunctionLocalCrash.md, on top of a scoping divergence from
EmperorPenguin. Should turn green on BabyPenguin once the call binder rejects non-function callees
cleanly (E_CALL_NOT_FUNCTION) and a name is not shadowed before its declaration point.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
fun foo(a: i64) -> i64 { return a + 1; }
initial {
    let x : i64 = foo(1);
    let foo : i64 = 3;
    println(cast<string>(x));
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
`
ExpectedStderr: DISCARD
