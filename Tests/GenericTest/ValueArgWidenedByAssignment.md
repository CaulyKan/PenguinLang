# ValueArgWidenedByAssignment

## Description
Widening the type argument is legal when the element is a VALUE type: `List<i64>` → `List<mut i64>`
assigns fine because i64 elements are copies — a "mutable" view of a copy cannot touch the list
(assignment compatibility ignores mutability for value types). Prints 5. Companion cases:
ImmutableArgNotWidenedByAssignment.md (reference-type argument: rejected),
MutableArgDroppedByAssignment.md (dropping mutability).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let lv : mut _utils.List<i64> = new _utils.List<i64>();
    lv.push(5);
    let lm : _utils.List<mut i64> = lv;
    println(cast<string>(lm.at(0).some));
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
ExpectedStdout: EQUALS `5
`
ExpectedStderr: DISCARD
