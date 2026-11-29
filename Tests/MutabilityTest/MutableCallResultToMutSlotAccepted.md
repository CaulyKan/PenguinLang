# MutableCallResultToMutSlotAccepted
## Description
F7, the accepted direction of the call-result case: a producer that declares
`-> mut RFoo` hands out a mutable view, so the same slot store is legal. This is
the sanctioned way to migrate an "immutable call result into a mut slot" site
without a cast.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo {
    impl IReferenceType;
    v: mut i64 = 0;
    fun setVal(mut this, x: i64) {
        this.v = x;
    }
}

fun make_mut() -> mut RFoo {
    return new RFoo();
}

initial {
    let b : mut RFoo = make_mut();
    b.setVal(5);
    println(cast<string>(b.v));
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
ExpectedStdout: EQUALS `5
`
ExpectedStderr: DISCARD
