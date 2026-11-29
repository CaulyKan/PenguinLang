# ImmutableRefArgToImmutableParamAccepted

## Description
The legal argument directions around a NON-`mut` reference parameter: an immutable reference
argument and a mutable reference argument are both accepted (dropping mutability at a call
boundary is always allowed), and the callee's read-only method observes the caller's object.
Prints 0 for the immutable binding and 5 for the mutable one.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class Counter { n: i32 = 0; tag: string = ""; fun get(this) -> i32 { return this.n; } }
fun read_it(c: Counter) -> i32 { return c.get(); }
initial {
    let a : Counter = new Counter();
    println(cast<string>(read_it(a)));
    let b : mut Counter = new Counter();
    b.n = 5;
    println(cast<string>(read_it(b)));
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
ExpectedStdout: EQUALS `0
5
`
ExpectedStderr: DISCARD
