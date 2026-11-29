# DeepValueTypeToMutSlotAccepted
## Description
F7 deep-value exemption: a store into a `mut T` slot is a COPY when T is a
deep value type (a primitive, an all-value enum, or a value class whose fields
are all deep value types). Writes through the slot cannot reach a shared object,
so the store is legal: `let mi : mut i64 = i`, `let mc : mut Color = c`, and
`let mv : mut VPair = v` all compile, and `mv.x = 3` mutates the copy only.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
enum Color {
    red;
    green;
}

class VPair {
    x: mut i64 = 0;
    y: mut i64 = 0;
}

initial {
    let i : i64 = 7;
    let mi : mut i64 = i;
    let c : Color = new Color.red();
    let mc : mut Color = c;
    let v : VPair = new VPair();
    let mv : mut VPair = v;
    mv.x = 3;
    println(cast<string>(mi) + ":" + cast<string>(mv.x));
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
ExpectedStdout: EQUALS `7:3
`
ExpectedStderr: DISCARD
