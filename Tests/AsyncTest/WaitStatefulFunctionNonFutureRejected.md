# WaitStatefulFunctionNonFutureRejected
## Description
NEGATIVE test — a `wait f()` whose callee is STATEFUL (its body contains
wait/yield, implicit async) and whose return type is NOT IFuture is a compile
error: a suspending function must surface as an IFuture, otherwise the wait is
ambiguous between a timer (an integer result) and a completion wait.
`sf() -> i64` contains `wait;`, so `let a : i64 = wait sf();` must be rejected
with a diagnostic recommending that async functions return IFuture.

## Apply To
* BabyPenguin
* EmperorPenguin Pass1 (SKIP if 'EmperorPenguin Pass2' PASS)
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
fun sf() -> i64 {
    wait;
    return 5;
}

initial {
    let a : i64 = wait sf();
    println(cast<string>(a));
}
```

## Compile
Args: `--enable-coroutine`
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: CONTAINS `requires the callee to return IFuture<T>`
