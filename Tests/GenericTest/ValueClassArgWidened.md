# ValueClassArgWidened

## Description
A pure value class qualifies as a value-type argument. `Pt` is auto-classified as a
value class and both of its fields are primitives, so `List<Pt>` assigns to
`List<mut Pt>` legally — a `mut` view of a `Pt` copy cannot reach anything shared.
Prints `zero`.

Companion: ValueClassWithRefPayloadEnumFieldArgNotWidened.md (a class whose field
holds an enum with a reference payload is rejected).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class Pt {
    x: i64 = 0;
    y: i64 = 0;
}
initial {
    let lp : mut _utils.List<Pt> = new _utils.List<Pt>();
    let p : Pt = new Pt();
    lp.push(p);
    let lm : _utils.List<mut Pt> = lp;
    if (lm.at(0).some.x == 0) {
        println("zero");
    } else {
        println("nonzero");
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
ExpectedStdout: EQUALS `zero
`
ExpectedStderr: DISCARD
