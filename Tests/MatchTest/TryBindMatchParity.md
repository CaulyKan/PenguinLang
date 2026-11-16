# TryBindMatchParity
## Description
`if (let n := v.some) B else E` and the corresponding two-arm match produce byte-identical output for the same inputs — the match's payload arm reuses the try-bind machinery.

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
enum Opt { some: i64; none; }
fun with_trybind(v: Opt) -> string {
    if (let n := v.some) {
        return "some:" + cast<string>(n);
    } else {
        return "none";
    };
}
fun with_match(v: Opt) -> string {
    return match (v) {
        some(n) => "some:" + cast<string>(n);
        none    => "none";
    };
}
initial {
    println(with_trybind(new Opt.some(4)));
    println(with_match(new Opt.some(4)));
    println(with_trybind(new Opt.none()));
    println(with_match(new Opt.none()));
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
ExpectedStdout: EQUALS `some:4
some:4
none
none
`
ExpectedStderr: DISCARD
