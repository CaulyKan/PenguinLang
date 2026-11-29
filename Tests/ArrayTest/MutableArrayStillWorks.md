# MutableArrayStillWorks
## Description
Regression guard for the array default-mutability fix: an explicit `mut array<i32>` binding keeps the full surface — `set` writes, `at` reads, `size`, for-in iteration (`iter` takes the receiver mut-to-immut). Nothing about the mut path changed.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let a : mut array<i32> = create_array(3, 0);
    a.set(0, 10);
    a.set(1, 20);
    a.set(2, 30);
    a.set(9, 99);
    println("size=" + cast<string>(a.size()));
    println("a1=" + cast<string>(a.at(1).some));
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
a1=20
sum=60
`
ExpectedStderr: DISCARD
