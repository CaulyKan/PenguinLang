# ImmutableValueArgToMutParamAllowed

## Description
An IMMUTABLE value-type argument may be passed to a `mut` value-type parameter: the value is a
DEEP value type (an integer primitive, and a value class whose fields are all primitives), so the
callee receives a copy and its writes can never reach a shared object held by the caller. This
pins the value-type exemption of the F2d argument mutability rule (the assignment inside the
callee is legal, but the caller's own value is unchanged: prints 1 and 0).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class Val { v: i32 = 0; }
fun bump(n: mut i32) { n = n + 1; }
fun set_v(x: mut Val) { x.v = 7; }
initial {
    let n : i32 = 1;
    bump(n);
    println(cast<string>(n));
    let x : Val = new Val();
    set_v(x);
    println(cast<string>(x.v));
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
0
`
ExpectedStderr: DISCARD
