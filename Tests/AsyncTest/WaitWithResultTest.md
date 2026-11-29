# WaitWithResultTest
## Description
Wait on a spawning computation and get its result. The callee `test()` is
stateful (its body has `wait;`), so `wait test()` is a compile error under the
F2w rule — a suspending function must surface as an IFuture. The new idiom
spawns it with `async` and waits on the resulting future.

## Apply To
* BabyPenguin
* EmperorPenguin Pass3

## Test Code
```
    initial {
        let f : IFuture<i64> = async test();
        let a : i64 = wait f;
        print(cast<string>(a));
    }
    fun test() -> i64 {
        print("1");
        wait;
        print("2");
        return 3;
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
ExpectedStdout: EQUALS `123`
ExpectedStderr: DISCARD
