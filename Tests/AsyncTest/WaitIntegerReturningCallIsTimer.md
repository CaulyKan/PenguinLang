# WaitIntegerReturningCallIsTimer
## Description
`wait f()` on a STATELESS function returning an integer is the TIMER form: the
call runs first and its result is the tick count (the same semantics as
`wait (f());` on a plain integer expression). `delay()` returns 3, so after
`wait delay();` the simulation clock is exactly at tick 3.

## Apply To
* BabyPenguin
* EmperorPenguin Pass1 (SKIP if 'EmperorPenguin Pass2' PASS)
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
fun delay() -> i32 {
    return 3;
}

initial {
    wait delay();
    println(cast<string>(_sim_now()));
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
ExpectedStdout: EQUALS `3
`
ExpectedStderr: DISCARD
