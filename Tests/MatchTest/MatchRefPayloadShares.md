# MatchRefPayloadShares
## Description
A REFERENCE-type payload (class implementing IReferenceType) binding shares the original object: calling a `mut this` method through the binding mutates the object the scrutinee holds — visible from the outside reference afterwards.

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class Cell { impl IReferenceType; v: i64; fun new(mut this, s: i64) { this.v = s; } fun add(mut this, d: i64) { this.v = this.v + d; } }
enum Hold { cell: mut Cell; empty; }
initial {
    let c : mut Cell = new Cell(100);
    let h : Hold = new Hold.cell(c);
    match (h) {
        cell(cc) => { cc.add(5); };
        empty    => { };
    };
    println(cast<string>(c.v));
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
ExpectedStdout: EQUALS `105
`
ExpectedStderr: DISCARD
