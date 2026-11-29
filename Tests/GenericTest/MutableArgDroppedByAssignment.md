# MutableArgDroppedByAssignment

## Description
The safe direction between the two element-mutability types: a `List<mut RFoo>` (mutable-element list)
can be assigned to a `List<RFoo>` slot — dropping mutability never grants anything. The elements are
shared (RFoo is a reference type) and stay readable through the immutable-element view. Prints 2.
Companion cases: ImmutableArgNotWidenedByAssignment.md (the rejected direction),
ValueArgWidenedByAssignment.md (value-type argument).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo { val: mut i64 = 0; tag: string = ""; fun new(mut this, v: i64) { this.val = v; } fun setVal(mut this, v: i64) { this.val = v; } fun getVal(this) -> i64 { return this.val; } }
initial {
    let lm : mut _utils.List<mut RFoo> = new _utils.List<mut RFoo>();
    lm.push(new RFoo(2));
    let lf : _utils.List<RFoo> = lm;
    println(cast<string>(lf.at(0).some.getVal()));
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
ExpectedStdout: EQUALS `2
`
ExpectedStderr: DISCARD
