# EnumPayloadMutCallOnImmutableEnumRejected

## Description
An enum payload read through an IMMUTABLE enum binding is an immutable view: `e.some.inc()`
(`e : Box`) must be rejected on every compiler. Companion: EnumPayloadChainOnMutableEnumAllowed.md
(the mutable side, red on all compilers today).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class Leaf { v: i32 = 0; fun inc(mut this) { this.v = this.v + 1; } }
enum Box { some: Leaf; none; }
initial {
    let e : Box = new Box.some(new Leaf());
    e.some.inc();
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: CONTAINS `E_TYPE_MISMATCH`
