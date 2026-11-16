# MatchOrPayloadMember
## Description
Negative: an or-pattern member that carries a payload binding (`none | some(x)`) must fail compilation with E_PATTERN_TYPE_MISMATCH — or members are payload-less variants or literals only.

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
        none | some(x) => println("x");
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
