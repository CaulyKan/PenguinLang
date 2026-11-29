# TickIsPlainIdentifier
## Description
`tick` is an ORDINARY IDENTIFIER on both compilers — it is not a keyword. The long timer-wait form `wait n tick;` was deleted by the scheduler design M0 (only `wait n;` exists — see TimingTest/WaitTickExplicitUnit), so nothing in the language needs the word and reserving it only split the compilers: a program using `tick` as a name compiled on BabyPenguin (whose grammar never had the word) but failed on EmperorPenguin, whose lexer still turned it into a `Tick` keyword token. That token type is gone now.

This program uses `tick` in every name position at once and must build and run identically everywhere: a class field (`TickBox.tick`), a constructor parameter shadowing it, a free function (`tick`), that function's own parameter (`tick`), a local variable in `initial`, and a call through a helper from a scope where the function name is not shadowed. The output pins the values read through each position.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class TickBox {
    tick: i64;
    fun new(mut this, tick: i64) { this.tick = tick; }
    fun get(this) -> i64 { return this.tick; }
}

fun tick(tick: i64) -> i64 { return tick * 2; }

fun call_tick(x: i64) -> i64 { return tick(x); }

initial {
    let tick: i64 = 3;
    let t = new TickBox(tick + 1);
    let ticks: i64 = call_tick(tick);
    println("var=" + cast<string>(tick));
    println("field=" + cast<string>(t.get()));
    println("fun=" + cast<string>(ticks));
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
ExpectedStdout: EQUALS `var=3
field=4
fun=6
`
ExpectedStderr: DISCARD
