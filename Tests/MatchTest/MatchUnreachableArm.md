# MatchUnreachableArm
## Description
Negative: an arm whose variants are already fully covered by earlier unguarded arms (duplicate `none`) must fail compilation with E_UNREACHABLE_MATCH_ARM.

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
    let r : string = match (new Opt.none()) {
        some(n) => "s";
        none    => "n";
        none    => "dup";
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
