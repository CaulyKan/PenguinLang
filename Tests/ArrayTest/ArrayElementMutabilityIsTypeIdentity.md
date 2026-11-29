# ArrayElementMutabilityIsTypeIdentity
## Description
Element mutability is part of the array TYPE identity: `array<RFoo>` and
`array<mut RFoo>` are different types, and gaining the mutable element view
over a REFERENCE element is rejected (the F2c type-argument rule — a mutable
element view could write through a shared reference object). The array itself
is immutable in both spellings; the rejection is purely about the element
argument.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo {
    tag: string;
    v: mut i64 = 0;
    fun new(mut this) { this.tag = "t"; }
}
initial {
    let f : RFoo = new RFoo();
    let a : array<RFoo> = create_array<RFoo>(2, f);
    let b : array<mut RFoo> = a;
    println(cast<string>(b.size()));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
