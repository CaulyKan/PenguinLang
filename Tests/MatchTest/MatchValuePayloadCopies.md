# MatchValuePayloadCopies
## Description
A VALUE payload bound with `mut` is a local copy: reassigning the binding inside the arm does not affect the scrutinee (the enum still holds the original payload value). Also exercises a bare-binding arm over a string scrutinee.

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
    let v : mut Opt = new Opt.some(10);
    match (v) {
        some(mut n) => { n = n + 1; println(cast<string>(n)); };
        none        => { };
    };
    println(cast<string>(v.some));
    let s : string = "abc";
    match (s) {
        t => { println(t); };
    };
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
ExpectedStdout: EQUALS `11
10
abc
`
ExpectedStderr: DISCARD
