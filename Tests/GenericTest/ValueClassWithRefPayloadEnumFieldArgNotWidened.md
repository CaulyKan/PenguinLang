# ValueClassWithRefPayloadEnumFieldArgNotWidened

## Description
The value-type rule for a type argument also looks INTO class fields: a class qualifies
only when it is a value class AND every one of its field types is itself a value type.
`Q` is explicitly declared a value class (`impl IValueType`, so a `Q` is copied on
assignment), but it holds a `Box` field and `Box` carries a reference-class payload
(`Leaf`). The copy shares that `Leaf`, so a `mut` view of a `Q` reaches it:
`List<Q>` must NOT be assignable to `List<mut Q>` (E_TYPE_MISMATCH). A shallow
"value class → allowed" rule accepts this program.

A plain class with the same field (`class P { box: Box = new Box.none(); }`) is already
rejected on both compilers by a different gate: the automatic value/reference
classification recurses into enum payloads, so `P` is a reference class. The explicit
`impl IValueType` is what makes this case exercise the field-recursion half of the rule.

Companions: ValueClassArgWidened.md (a pure value class → legal),
EnumWithReferencePayloadArgNotWidened.md (the enum itself as the argument).

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin —
the type-argument rule landed on BabyPenguin on 2026-11-25). EmperorPenguin accepts the
assignment: it has no type-argument mutability check at assignments yet. Should turn
green together with EnumWithReferencePayloadArgNotWidened.md.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class Leaf {
    v: i32 = 0;
    tag: string = "";
}
enum Box {
    some: Leaf;
    none;
}
class Q {
    impl IValueType;
    box: Box = new Box.none();
    n: i32 = 0;
}
initial {
    let lq : mut _utils.List<Q> = new _utils.List<Q>();
    let lm : _utils.List<mut Q> = lq;
}
```

## Compile
Args: `${PENGUIN_ROOT}/EmperorPenguin/src/utils.penguin`
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: CONTAINS `E_TYPE_MISMATCH`
