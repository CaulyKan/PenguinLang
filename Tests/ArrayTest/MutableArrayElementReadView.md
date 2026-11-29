# MutableArrayElementReadView
## Description
`array<mut T>` (F3-A) is a legal array type: the ELEMENT read view is mutable.
`a.at(0)` on an `array<mut RFoo>` yields `Option<mut RFoo>`, so the extracted
reference element is a mutable view and a `mut this` method called on it
mutates the object stored inside the array (the same object `f` aliases).
The container view only gates `set`/`fill`, it is orthogonal to the element
view: the same test writes a slot through a `mut array<...>` container.
Seeding/`set`ting an `array<mut RFoo>` from a reference value requires a MUTABLE
view of it (F7: the value slot obeys the immut->mut rule), so `f`/`g` are
declared `let mut`; the expected output is unchanged.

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
    fun setVal(mut this, x: i64) { this.v = x; }
}
initial {
    let mut f = new RFoo();
    let mut g = new RFoo();
    let a : mut array<mut RFoo> = create_array<mut RFoo>(2, f);
    if (let e := a.at(0).some) {
        e.setVal(99);
    }
    a.set(1, g);
    println(cast<string>(f.v));
    println(cast<string>(a.at(0).some.v));
    println(cast<string>(a.at(1).some.v));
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
99
0
`
ExpectedStderr: DISCARD
