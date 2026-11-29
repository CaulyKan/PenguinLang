# WaitOnFutureReturningCall
## Description
`wait f()` on a call whose declared return type is IFuture<T> waits for that
future's result and yields the T value. `start()` returns the IFuture<i64>
created by `async work()`, so `let a : i64 = wait start();` reads 42 (not the
future object and not a timer).

## Apply To
* BabyPenguin
* EmperorPenguin Pass1 (SKIP if 'EmperorPenguin Pass2' PASS)
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
fun work() -> i64 {
    wait;
    return 42;
}

fun start() -> IFuture<i64> {
    let f : IFuture<i64> = async work();
    return f;
}

initial {
    let a : i64 = wait start();
    println(cast<string>(a));
}
```

## Compile
Args: `--enable-coroutine`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `42
`
ExpectedStderr: DISCARD
