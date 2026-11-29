# DerivedViewChainFollowsMutableBase

## Description
Reading an Auto field through a MUTABLE base yields a mutable view, at every chain depth: inside
`mut this` methods, `this.mid.leaf.inc()` (three levels) and `h.mid.bump()` (two levels) must compile.
Prints 2.

RED SENTINEL (known-broken on BabyPenguin, green on EmperorPenguin Pass2/Pass3 — captured
2026-11-24 during the mutability follow-up round; pre-existing). Root cause: BabyPenguin's
`ICodeContainer.ResolveMemberAccessExpressionSymbol` (BabyPenguin/SemanticInterface/ICodeContainer.cs)
returns the member's declared type and drops the mutability the MutableSymbolProxy computed, so a
derived receiver always looks immutable. Should turn green once the read path follows the base view.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class Leaf { v: i32 = 0; fun inc(mut this) { this.v = this.v + 1; } }
class Mid { leaf: Leaf = new Leaf(); fun bump(mut this) { this.leaf.inc(); } }
class Holder { mid: Mid = new Mid(); fun bump(mut this) { this.mid.leaf.inc(); } fun get(this) -> i32 { return this.mid.leaf.v; } }
enum Box { some: Leaf; none; }
initial {
    let h : mut Holder = new Holder();
    h.bump();
    h.mid.bump();
    println(cast<string>(h.get()));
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
ExpectedStdout: EQUALS `2
`
ExpectedStderr: DISCARD
