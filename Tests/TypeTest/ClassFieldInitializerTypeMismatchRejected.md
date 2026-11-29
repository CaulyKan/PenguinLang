# ClassFieldInitializerTypeMismatchRejected

## Description
A class field initializer must match the field'\''s declared type: a string cannot initialize an `i64` field. BabyPenguin rejects. EmperorPenguin accepts the program (it only fails later, at the link step, on the malformed IR).

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin — captured 2026-11-25; pre-existing). EmperorPenguin stores the value without asking whether its type is compatible with the declared type of the slot (a global initializer / a class field initializer is a typed slot just like a `let` with an annotation). Should turn green once EmperorPenguin applies its assignment-compatibility rule at this position as well.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3



## Test Code
```
class A { x: i32 = "text"; }
initial {
    let a : A = new A();
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
