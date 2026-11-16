# MatchLiteralDispatch
## Description
Literal arms over i64 (single + or), string (single + binding fallback), and bool (true/false pair is exhaustive with no wildcard).

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
fun kind(n: i64) -> string {
    return match (n) {
        0      => "zero";
        7 | 8  => "lucky";
        _      => "num";
    };
}
fun greet(name: string) -> string {
    return match (name) {
        "bob"  => "hi bob";
        "alice" => "hey alice";
        other  => "who?";
    };
}
fun flag(b: bool) -> string {
    return match (b) {
        true  => "T";
        false => "F";
    };
}
initial {
    println(kind(0));
    println(kind(7));
    println(kind(8));
    println(kind(9));
    println(greet("bob"));
    println(greet("alice"));
    println(greet("carol"));
    println(flag(true));
    println(flag(false));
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
ExpectedStdout: EQUALS `zero
lucky
lucky
num
hi bob
hey alice
who?
T
F
`
ExpectedStderr: DISCARD
