# EnumWithReferencePayloadArgNotWidened

## Description
A type argument counts as a value type only when a `mut` view of it cannot reach a
shared reference object — and that is decided all the way down, not from the type's
outer shape. `Box` is an enum, so the `Box` value itself is copied on assignment, but
its `some` payload is a reference class (`Leaf`), and that `Leaf` is shared. Assigning
`List<Box>` to `List<mut Box>` would hand out mutable `Leaf` views of objects the
source list still holds, so the assignment itself must be rejected (E_TYPE_MISMATCH).
Without the check BabyPenguin accepted this program, and a following
`lm.at(0).some.some.inc()` wrote the `Leaf` stored in `lf` (measured: it printed 1).

Companions: PayloadlessEnumArgWidened.md (no payload → legal),
ValueClassWithRefPayloadEnumFieldArgNotWidened.md (the same enum inside a class field).

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin —
the type-argument rule landed on BabyPenguin on 2026-11-25). EmperorPenguin accepts the
assignment: it has no type-argument mutability check at assignments yet, and it shares
ONE specialization between `List<Box>` and `List<mut Box>`. That coincidence hides the
hole in the longer "assignment + call" form (there the element read out of `lm` comes
back immutable and only the `mut this` call is rejected), which is why this case stops
at the assignment. Should turn green once EmperorPenguin's specialization identity
includes type-argument mutability and its assignment rule carries the same deep
value-type rule.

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
initial {
    let lf : mut _utils.List<Box> = new _utils.List<Box>();
    let lm : _utils.List<mut Box> = lf;
}
```

## Compile
Args: `${PENGUIN_ROOT}/EmperorPenguin/src/utils.penguin`
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: CONTAINS `E_TYPE_MISMATCH`
