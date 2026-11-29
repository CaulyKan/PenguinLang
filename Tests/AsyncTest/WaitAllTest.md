# WaitAllTest
## Description
Explicit wait on a spawning async function call. `test()` is stateful (it
`wait`s), so `wait test()` itself is a compile error under the F2w rule — the
explicit wait goes through the IFuture returned by `async test()` instead.

## Apply To
* BabyPenguin
* EmperorPenguin Pass3

## Test Code
```
    initial {
        let f : IFuture<i32> = async test();
        wait f;
        print("3");
    } 
    fun test() -> i32 {
        print("1");
        wait;
        print("2");
        return 0;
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
