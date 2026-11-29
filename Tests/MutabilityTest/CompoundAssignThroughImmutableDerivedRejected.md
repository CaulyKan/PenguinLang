# CompoundAssignThroughImmutableDerivedRejected

## Description
A compound assignment is an assignment: `h.leaf.v += 1` with an immutable `h : Holder` writes an Auto
field through an immutable base and must be rejected.

RED SENTINEL (known-broken on BabyPenguin, green on EmperorPenguin Pass2/Pass3 — captured
2026-11-24 during the mutability follow-up round; pre-existing). BabyPenguin compiles it and prints 1.
Root cause: BabyPenguin's compound-assignment lowering (ICodeContainer.cs, the `+=` path) emits the
read-modify-write without going through the assignment mutability check; EmperorPenguin rewrites the
compound assignment into a plain assignment, which is checked. Should turn green once BabyPenguin
reuses the assignment check.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class Leaf { v: i32 = 0; }
class Holder { leaf: Leaf = new Leaf(); }
initial {
    let h : Holder = new Holder();
    h.leaf.v += 1;
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
