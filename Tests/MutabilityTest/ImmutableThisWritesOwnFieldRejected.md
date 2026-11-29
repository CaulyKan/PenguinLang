# ImmutableThisWritesOwnFieldRejected

## Description
A method with an IMMUTABLE receiver (`fun touch(this)`) cannot write the receiver's Auto field, even
when it spells the target as `this.f`: the write lands in an object the caller may hold immutably.
Must be rejected.

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, green on BabyPenguin — captured
2026-11-24 during the mutability follow-up round; pre-existing). EmperorPenguin compiles it and
prints 1. Root cause: the field-write check in EmperorPenguin's
`EmperorPenguin/src/bound/SemanticBindBodies.penguin` skips every write whose base is `this`
without looking at whether `this` is mutable. Should turn green once the skip applies only to a
mutable `this` (constructors and `mut this` methods).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class A { f: i32 = 0; tag: string = ""; fun touch(this) { this.f = 1; } }
initial {
    let a : A = new A();
    a.touch();
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
