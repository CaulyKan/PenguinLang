# GlobalInitializerTypeMismatchRejected

## Description
A global variable'\''s initializer must match the declared type: an object of the unrelated class `B` cannot initialize a global of class type `A`. BabyPenguin rejects with `Cant assign type B to type A`. EmperorPenguin accepts the program, which then reads the object with the wrong layout and prints garbage (0).

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin — captured 2026-11-25; pre-existing). EmperorPenguin stores the value without asking whether its type is compatible with the declared type of the slot (a global initializer / a class field initializer is a typed slot just like a `let` with an annotation). Should turn green once EmperorPenguin applies its assignment-compatibility rule at this position as well.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3



## Test Code
```
class A { x: i64 = 0; tag: string = "a"; }
class B { y: i64 = 0; tag: string = "b"; }
let g : A = new B();
initial {
    println(cast<string>(g.x));
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
