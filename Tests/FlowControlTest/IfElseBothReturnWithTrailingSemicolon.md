# IfElseBothReturnWithTrailingSemicolon
## Description
A non-void function whose body ends with `if/else` where BOTH branches return, followed by a trailing `;` (the semicolon after the block-like statement), must be accepted: the return-path check has to skip trailing empty statements when picking the block's controlling statement. EmperorPenguin used to report `E_RETURN_MISSING` here (the `;` parses as an empty void statement which became the "last" statement of the block, and the always-returns analysis only looked at the literal last statement) while BabyPenguin accepted it — fixed by skipping trailing empty statements in `expr_always_returns` / `stmt_always_returns` (SemanticValidateControlFlow.penguin). Found while enabling EmperorPenguin Pass1 for TryBindMatchParity (match expression m4).

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1

## Test Code
```
enum Opt { some: i64; none; }
fun f(c: bool) -> string {
    if (c) {
        return "a";
    } else {
        return "b";
    };
}
fun g(v : Opt) -> string {
    if (let n := v.some) {
        return "some:" + cast<string>(n);
    } else {
        return "none";
    };
}
initial {
    println(f(true));
    println(f(false));
    println(g(new Opt.some(4)));
    println(g(new Opt.none()));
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
ExpectedStdout: EQUALS `a
b
some:4
none
`
ExpectedStderr: DISCARD
