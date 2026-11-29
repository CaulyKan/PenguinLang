# NestedArrayDefaultImmutable
## Description
Nested native arrays `array<array<i32>>` after the default-immutability fix: reference elements stay SHARED (writing `inner` through its mut binding is visible through `grid`), `set` on the mut outer binding swaps a row reference, and for-in over the outer array yields immutable row bindings whose read surface (`size`/`at`) works.

RED on EmperorPenguin Pass2/Pass3 today (known — see ArrayElementTypesNotAssignable.md): `create_array(2, 5)` / `create_array(2, 7)` become `array<i64>` on EmperorPenguin (the literals are inferred as i64) and are accepted as `array<i32>`, so the rows are read with the wrong stride (prints `g01=0 … sum=16` instead of `g01=5 … sum=28`). Should turn green with the same fix.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let inner : mut array<i32> = create_array(2, 5);
    let grid : mut array<array<i32>> = create_array(2, inner);
    println("gridsize=" + cast<string>(grid.size()));
    println("g01=" + cast<string>(grid.at(0).some.at(1).some));
    inner.set(0, 9);
    println("shared=" + cast<string>(grid.at(1).some.at(0).some));
    let other : mut array<i32> = create_array(2, 7);
    grid.set(1, other);
    println("g10=" + cast<string>(grid.at(1).some.at(0).some));
    let total : mut i32 = 0;
    for (let row in grid) {
        let j : mut u64 = 0;
        while (j < row.size()) {
            total += row.at(j).some;
            j = j + 1;
        }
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
ExpectedStdout: EQUALS `gridsize=2
g01=5
shared=9
g10=7
sum=28
`
ExpectedStderr: DISCARD
