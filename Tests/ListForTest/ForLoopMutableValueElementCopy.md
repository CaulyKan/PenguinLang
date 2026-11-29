# ForLoopMutableValueElementCopy
## Description
R2 + R3 (F3-B): a for loop always desugars to `iter()`, and a mutable loop variable over an immutable
VALUE-type element is legal — it is a mutable COPY, not a view. `let mut x` over `_utils.List<i64>`
therefore reassigns the copy; the container keeps its elements (output is the bumped copies followed by
the original elements).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let a : mut _utils.List<i64> = new _utils.List<i64>();
    a.push(1);
    a.push(2);
    for (let mut x in a) {
        x = x + 10;
        print(cast<string>(x) + ",");
    }
    for (let y in a) {
        print(cast<string>(y) + ",");
    }
}
```

## Compile
Args: `${PENGUIN_ROOT}/EmperorPenguin/src/utils.penguin`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `11,12,1,2,`
ExpectedStderr: DISCARD
