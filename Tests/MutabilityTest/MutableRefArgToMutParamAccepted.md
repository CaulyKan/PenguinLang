# MutableRefArgToMutParamAccepted

## Description
Passing a MUTABLE reference-typed value to a `mut` reference parameter is the legal direction:
`let c : mut Counter = new Counter()` gives the caller a mutable view, so `bump_it(c)` may hand it
to `c: mut Counter` and the callee's write is visible to the caller. Pins that the F2d argument
mutability check does not reject this (mutable -> mutable), and that the callee really mutates the
caller's object (prints 1).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class Counter { n: i32 = 0; tag: string = ""; fun bump(mut this) { this.n = this.n + 1; } }
fun bump_it(c: mut Counter) { c.bump(); }
initial {
    let c : mut Counter = new Counter();
    bump_it(c);
    println(cast<string>(c.n));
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
ExpectedStdout: EQUALS `1
`
ExpectedStderr: DISCARD
