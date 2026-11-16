# MatchFullAndShortPath
## Description
Full variant path (`Opt.some(n)` / `Opt.none`) and short name (`some(n)` / `none`) are equivalent spellings of the same arm. Also covers a GENERIC full path (`Maybe<i64>.some(n)`) — EmperorPenguin initially rejected generic prefixes (`generic variant-pattern prefix 'Maybe<i64>' is not supported`) while BabyPenguin accepted them (its prefix resolution goes through the type resolver); fixed by parsing the prefix as a TypeSpecifier and resolving it through the ordinary type-annotation path.

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
enum Opt { some: i64; none; }
fun short(v: Opt) -> string {
    return match (v) {
        some(n) => "s" + cast<string>(n);
        none    => "n";
    };
}
fun full(v: Opt) -> string {
    return match (v) {
        Opt.some(n) => "s" + cast<string>(n);
        Opt.none    => "n";
    };
}
#template(T: type)
enum Maybe { some: T; none; }
fun generic_full(v: Maybe<i64>) -> string {
    return match (v) {
        Maybe<i64>.some(n) => "s" + cast<string>(n);
        Maybe<i64>.none    => "n";
    };
}
initial {
    println(short(new Opt.some(1)));
    println(full(new Opt.some(1)));
    println(short(new Opt.none()));
    println(full(new Opt.none()));
    println(generic_full(new Maybe<i64>.some(9)));
    println(generic_full(new Maybe<i64>.none()));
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
ExpectedStdout: EQUALS `s1
s1
n
n
s9
n
`
ExpectedStderr: DISCARD
