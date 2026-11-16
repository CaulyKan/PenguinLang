# MatchOrPattern
## Description
Or-patterns over payload-less variants (`on | off`) and over literals (`1 | 2 | 3`), combined with single-pattern arms and a wildcard fallback.

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
enum State { on; off; broken; }
fun label(s: State) -> string {
    return match (s) {
        on | off => "powered";
        broken   => "broken";
    };
}
fun bucket(n: i64) -> string {
    return match (n) {
        1 | 2 | 3   => "low";
        4 | 5       => "high";
        _           => "other";
    };
}
initial {
    println(label(new State.on()));
    println(label(new State.off()));
    println(label(new State.broken()));
    println(bucket(2));
    println(bucket(5));
    println(bucket(9));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `powered
powered
broken
low
high
other
`
ExpectedStderr: DISCARD
