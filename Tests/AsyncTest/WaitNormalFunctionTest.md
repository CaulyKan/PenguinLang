# WaitNormalFunctionTest
## Description
Wait on a normal (non-async, stateless) function call returning an integer.
`wait test()` is the TIMER form: `test()` runs first and its result (1) is the
tick count, so the wait expression's type is the timer's i64 (not test's i32).

## Apply To
* BabyPenguin
* EmperorPenguin Pass3

## Test Code
```
    initial {
        let a : i64 = wait test();
        println(cast<string>(a));
    } 
    fun test() -> i32 {
        println("test");
        return 1;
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
ExpectedStdout: EQUALS `test
1
`
ExpectedStderr: DISCARD
