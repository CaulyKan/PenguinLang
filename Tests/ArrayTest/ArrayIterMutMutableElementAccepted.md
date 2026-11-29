# ArrayIterMutMutableElementAccepted
## Description
R1/R4 (F3-B): `array<mut RFoo>` has mutable element views, so `iter_mut()` is legal — even through an
IMMUTABLE array alias (`let b : array<mut RFoo> = a;`). Writing through the yielded element views reaches
the shared array elements (prints 9). The array's own mutability only gates structural writes
(`set`/`fill`).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo { val: mut i64 = 0; tag: string = ""; fun new(mut this, v: i64) { this.val = v; } fun getVal(this) -> i64 { return this.val; } fun setVal(mut this, v: i64) { this.val = v; } }
initial {
    let a : mut array<mut RFoo> = create_array<mut RFoo>(1, new RFoo(1));
    let b : array<mut RFoo> = a;
    for (let x : mut RFoo in b.iter_mut()) {
        x.setVal(9);
    }
    print(cast<string>(a.at(0).some.getVal()));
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
ExpectedStdout: EQUALS `9`
ExpectedStderr: DISCARD
