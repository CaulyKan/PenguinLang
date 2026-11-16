# MatchBadPattern
## Description
Negative: a literal arm on an ENUM scrutinee must fail compilation with E_PATTERN_TYPE_MISMATCH (literal patterns only apply to primitive/bool/string scrutinees).

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
enum Opt { some: i64; none; }
initial {
    match (new Opt.some(1)) {
        5 => println("five");
        _ => println("other");
    };
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: 1
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
