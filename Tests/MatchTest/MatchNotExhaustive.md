# MatchNotExhaustive
## Description
Negative: an enum match missing a variant must fail compilation with E_MATCH_NOT_EXHAUSTIVE naming the missing variant (`none`).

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
    let r : string = match (new Opt.some(1)) {
        some(n) => "s";
    };
    println(r);
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: 1
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
