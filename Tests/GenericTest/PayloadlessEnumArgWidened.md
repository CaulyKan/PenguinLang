# PayloadlessEnumArgWidened

## Description
The value-type rule for a type argument looks all the way down: an enum qualifies when
every one of its payload types is a value type, and a variant WITHOUT a payload is no
obstacle. `Color` has two payload-less variants, so `List<Color>` assigns to
`List<mut Color>` legally — a `mut` view of a `Color` copy cannot reach anything
shared. Prints `green`.

Companion: EnumWithReferencePayloadArgNotWidened.md (an enum whose payload is a
reference class is rejected).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
enum Color {
    red;
    green;
}
initial {
    let lc : mut _utils.List<Color> = new _utils.List<Color>();
    lc.push(new Color.green());
    let lm : _utils.List<mut Color> = lc;
    if (lm.at(0).some is Color.green) {
        println("green");
    } else {
        println("red");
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
ExpectedStdout: EQUALS `green
`
ExpectedStderr: DISCARD
