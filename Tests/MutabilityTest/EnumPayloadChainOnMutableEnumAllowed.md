# EnumPayloadChainOnMutableEnumAllowed

## Description
An enum payload whose declared type carries no mutability marker follows the enum value's view, like
an Auto field: through a MUTABLE enum binding, `e.some.inc()` and `e.some.v = ...` must compile.
Prints 11.

RED SENTINEL (known-broken on ALL compilers today — captured 2026-11-24 during the mutability
follow-up round; pre-existing). Both compilers reject the call with `Cant use !mut Leaf as 'this'
param of type mut Leaf`. Root cause: the payload read does not follow the enum value's mutability
(BabyPenguin: ICodeContainer.cs ResolveMemberAccessExpressionSymbol; EmperorPenguin:
SemanticBindExprMember.penguin, the enum-member branch builds the payload type without
`with_mutability(base_type.mutability)`). Should turn green everywhere once payload reads follow
the enum view. Companions: EnumPayloadMutCallOnImmutableEnumRejected.md (the immutable side).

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
    let e : mut Box = new Box.some(new Leaf());
    e.some.inc();
    e.some.v = e.some.v + 10;
    println(cast<string>(e.some.v));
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
ExpectedStdout: EQUALS `11
`
ExpectedStderr: DISCARD
