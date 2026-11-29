# ImmutableRefArgToMutCtorParamRejected

## Description
A constructor argument is a call boundary like any other: passing an IMMUTABLE reference-typed
value to a constructor parameter declared `mut` must be rejected with `E_MUTABILITY`, for the same
reason as a plain call — the constructor would write through an object the caller holds immutably
(`Holder.new` stores `c` into the `mut` field and bumps it).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class Counter { n: i32 = 0; tag: string = ""; fun bump(mut this) { this.n = this.n + 1; } }
class Holder {
    c: mut Counter;
    fun new(mut this, c: mut Counter) { this.c = c; c.bump(); }
}
initial {
    let c : Counter = new Counter();
    let h : mut Holder = new Holder(c);
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
