# MatchGuardFallthrough
## Description
A failing guard must fall through to the NEXT arm (the `P && g` chain makes the whole arm condition false and the else chain continues), not skip the match. Two guarded arms in a row + unguarded same-variant arm + no-payload arm.

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
enum Opt { some: i64; none; }
fun pick(v: Opt) -> string {
    return match (v) {
        some(n) if (n > 100) => "big";
        some(n) if (n > 10)  => "mid";
        some(n)              => "small:" + cast<string>(n);
        none                 => "none";
    };
}
initial {
    println(pick(new Opt.some(500)));
    println(pick(new Opt.some(50)));
    println(pick(new Opt.some(5)));
    println(pick(new Opt.none()));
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
ExpectedStdout: EQUALS `big
mid
small:5
none
`
ExpectedStderr: DISCARD
