# MatchInterfaceScrutinee
## Description
Negative: an interface-typed scrutinee must fail compilation with E_MATCH_SCRUTINEE_NOT_MATCHABLE (class/interface dispatch is a V2 feature; only enum/numeric/bool/string/char scrutinees are matchable).

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
interface IVal { fun v(this) -> i64; }
class V { impl IReferenceType; x: i64; fun new(mut this, x: i64) { this.x = x; } impl IVal { fun v(this) -> i64 { return this.x; } } }
initial {
    let a : IVal = new V(3);
    match (a) {
        _ => println("x");
    };
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: 1
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
