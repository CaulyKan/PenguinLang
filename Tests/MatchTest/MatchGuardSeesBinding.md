# MatchGuardSeesBinding
## Description
Guards reference the arm's own payload binding (the core value of guards): `kw(s) if (s.length() > 3)`. Also covers cross-arm same binding name (both arms bind `s` — the later one must not read the earlier arm's variable) and guards over a different variant's binding.

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
enum Lex { kw: string; ident: string; punct; }
fun kind(l: Lex) -> string {
    return match (l) {
        kw(s)   if (s.length() > 3) => "long-kw:" + s;
        kw(s)                      => "kw:" + s;
        ident(s) if (s.length() > 2) => "long-ident:" + s;
        ident(s)                   => "ident:" + s;
        punct                      => "punct";
    };
}
initial {
    println(kind(new Lex.kw("let")));
    println(kind(new Lex.kw("if")));
    println(kind(new Lex.ident("alpha")));
    println(kind(new Lex.ident("x")));
    println(kind(new Lex.punct()));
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
ExpectedStdout: EQUALS `kw:let
kw:if
long-ident:alpha
ident:x
punct
`
ExpectedStderr: DISCARD
