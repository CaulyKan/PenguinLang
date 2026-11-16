# MatchWildcardMutBinding
## Description
Negative: `mut _` (the wildcard used as a mut binding name) must fail compilation — `_` cannot be a binding name (E_PATTERN_TYPE_MISMATCH).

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
        some(mut _) => println("x");
        none => println("n");
    };
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: 1
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
