# EnumMutPayloadMutableRefAccepted

## Description
The legal direction around a `mut` enum payload: a MUTABLE reference binding may be stored into an
explicitly `mut` payload declaration, and the write through the payload is observed by the caller's
binding (prints 99). Pins the accepted side of the F2d-b store-site rule so the new check cannot
tighten into rejecting mutable arguments.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo { v: i32 = 0; tag: string = ""; fun setVal(mut this, x: i32) { this.v = x; } }
enum Box { some: mut RFoo; none; }
initial {
    let f : mut RFoo = new RFoo();
    let b : mut Box = new Box.some(f);
    b.some.setVal(99);
    println(cast<string>(f.v));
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
ExpectedStdout: EQUALS `99
`
ExpectedStderr: DISCARD
