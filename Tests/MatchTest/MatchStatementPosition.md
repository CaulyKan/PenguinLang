# MatchStatementPosition
## Description
match in statement position (value discarded) with brace-block bodies containing `return` (function body) and `break` (loop body); the match's own type is void.

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
enum Opt { some: i64; none; }
fun pop(v: Opt) -> i64 {
    match (v) {
        some(n) => { return n; };
        none    => { let neg : i64 = 0; return neg - 1; };
    };
    return 0;
}
initial {
    println(cast<string>(pop(new Opt.some(5))));
    println(cast<string>(pop(new Opt.none())));
    let total : mut i64 = 0;
    let items : mut Opt = new Opt.some(3);
    while (true) {
        match (items) {
            some(n) => { total = total + n; items = new Opt.none(); };
            none    => { break; };
        };
    };
    println(cast<string>(total));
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
ExpectedStdout: EQUALS `5
-1
3
`
ExpectedStderr: DISCARD
