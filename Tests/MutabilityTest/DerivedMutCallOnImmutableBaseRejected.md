# DerivedMutCallOnImmutableBaseRejected

## Description
An Auto field read through an IMMUTABLE base is an immutable view: calling a `mut this` method on it
(`h.leaf.inc()`, `h : Holder`) must be rejected — the receiver check is type-based and covers derived
receivers on every compiler. BabyPenguin: `Cant use !mut Leaf as 'this' param of type mut Leaf`;
EmperorPenguin: `Cannot call method 'inc' with 'mut this' on an immutable binding`.
Companion: DerivedViewChainFollowsMutableBase.md (the mutable side, where BabyPenguin is still wrong).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class Leaf { v: i32 = 0; fun inc(mut this) { this.v = this.v + 1; } }
class Holder { leaf: Leaf = new Leaf(); }
initial {
    let h : Holder = new Holder();
    h.leaf.inc();
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: CONTAINS `E_TYPE_MISMATCH`
