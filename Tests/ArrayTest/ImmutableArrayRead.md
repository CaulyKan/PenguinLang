# ImmutableArrayRead
## Description
A bare `array<i32>` binding (no `mut` prefix) is immutable by default — the read surface (`at`/`size`/for-in through `iter`) must work through it. `create_array` returns `mut array<T>`; assigning it to an immutable binding is the legal mut-to-immut direction. Companion: ImmutableArraySetRejected (writes), MutableArrayStillWorks (mut bindings).

RED on EmperorPenguin Pass2/Pass3 today (known — see ArrayElementTypesNotAssignable.md): EmperorPenguin infers the literal `7` in `create_array(3, 7)` as i64, builds an `array<i64>` and accepts assigning it to `array<i32>`, so the 8-byte storage is read with i32 stride (prints `sum=14` instead of 21). BabyPenguin types the literal i32. Should turn green once array element types take part in assignment compatibility and literal inference matches BabyPenguin.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let a : array<i32> = create_array(3, 7);
    println("size=" + cast<string>(a.size()));
    println("a0=" + cast<string>(a.at(0).some));
    println("a2=" + cast<string>(a.at(2).some));
    if (a.at(3) is Option<i32>.none) {
        println("oob=none");
    }
    let total : mut i32 = 0;
    for (let v in a) {
        total += v;
    }
    println("sum=" + cast<string>(total));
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
ExpectedStdout: EQUALS `size=3
a0=7
a2=7
oob=none
sum=21
`
ExpectedStderr: DISCARD
