# NestedMutableArrayElement
## Description
Element mutability nests like any other array wrapper: the element of
`array<mut array<mut i64>>` is `mut array<mut i64>` — a mutable container view
of an array whose own elements are mutable. `grid.at(0).some` therefore
supports `set`, and the rows are shared references (the write is visible
through `inner`). The outer container stays `mut` to swap rows.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let inner : mut array<mut i64> = create_array<mut i64>(2, 0);
    inner.set(0, 7);
    let grid : mut array<mut array<mut i64>> = create_array<mut array<mut i64>>(2, inner);
    if (let row := grid.at(0).some) {
        row.set(1, 9);
        println(cast<string>(row.at(0).some) + "," + cast<string>(row.at(1).some));
    }
    println(cast<string>(inner.at(1).some));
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
ExpectedStdout: EQUALS `7,9
9
`
ExpectedStderr: DISCARD
