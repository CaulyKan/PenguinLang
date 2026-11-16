# MatchWildcardAndBindArm
## Description
`_` wildcard fallback and a bare-binding arm (binds the whole scrutinee value) both close the match; the binding is readable in the arm body.

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
enum Opt { some: i64; none; }
fun twice(v: Opt) -> i64 {
    let zero : i64 = 0;
    return match (v) {
        some(n) => n * 2;
        _       => zero;
    };
}
fun name(v: Opt) -> string {
    return match (v) {
        some(x) => "some";
        rest    => "empty";
    };
}
initial {
    println(cast<string>(twice(new Opt.some(21))));
    println(cast<string>(twice(new Opt.none())));
    println(name(new Opt.some(1)));
    println(name(new Opt.none()));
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
ExpectedStdout: EQUALS `42
0
some
empty
`
ExpectedStderr: DISCARD
