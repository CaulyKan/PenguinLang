# ImmutableArgElementViewNotUpgradedByMutArg

## Description
`List<mut RFoo>` and `List<RFoo>` are two different types. Elements of a `List<RFoo>` are IMMUTABLE
views, so calling a `mut this` method on an element must be rejected — no matter whether some other
`List<mut RFoo>` was instantiated earlier in the program. Here `List<mut RFoo>` is instantiated
FIRST, then the program writes through a `List<RFoo>` — compile must FAIL.

RED SENTINEL (known-broken on EmperorPenguin, correct on BabyPenguin — captured 2026-11-23 during the
mutability follow-up round; pre-existing, not introduced by it). Root cause: EmperorPenguin builds the
specialization name of a generic instantiation WITHOUT the mutability of its type arguments
(`serialize_bound_type_arg` / `serialize_bound_type` in `EmperorPenguin/src/bound/BoundType.penguin`
exclude mutability), so `List<mut RFoo>` and `List<RFoo>` share ONE specialization whose member
signatures were bound with the first type argument seen. With `List<mut RFoo>` first, `at()` returns
`Option<mut RFoo>` for both lists and the write through `List<RFoo>` compiles (and lands). Companion
positive case (the other order, a false rejection): MutArgElementViewSurvivesEarlierImmutableArg.md.
Both should turn green once EmperorPenguin's specialization identity includes type-argument mutability
(BabyPenguin rejects this program with "Cant use !mut RFoo as 'this' param of type mut RFoo").

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo { val: mut i64 = 0; tag: string = ""; fun new(mut this, v: i64) { this.val = v; } fun setVal(mut this, v: i64) { this.val = v; } fun getVal(this) -> i64 { return this.val; } }
initial {
    let lm : mut _utils.List<mut RFoo> = new _utils.List<mut RFoo>();
    let lf : mut _utils.List<RFoo> = new _utils.List<RFoo>();
    lf.push(new RFoo(1));
    lf.at(0).some.setVal(7);
}
```

## Compile
Args: `${PENGUIN_ROOT}/EmperorPenguin/src/utils.penguin`
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: CONTAINS `E_TYPE_MISMATCH`
