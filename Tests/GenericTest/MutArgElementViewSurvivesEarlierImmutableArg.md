# MutArgElementViewSurvivesEarlierImmutableArg

## Description
`List<mut RFoo>` and `List<RFoo>` are two different types: the mutability of an element view follows
the container's own type argument and must not depend on which instantiation the program happened to
use first. Here `List<RFoo>` is instantiated BEFORE `List<mut RFoo>`; elements read out of the
`List<mut RFoo>` must still be mutable views (RFoo is a reference type, so the element is shared and
`setVal` lands in the list) — prints 20.

RED SENTINEL (known-broken on EmperorPenguin, correct on BabyPenguin — captured 2026-11-23 during the
mutability follow-up round; pre-existing, not introduced by it). Root cause: EmperorPenguin builds the
specialization name of a generic instantiation WITHOUT the mutability of its type arguments
(`serialize_bound_type_arg` / `serialize_bound_type` in `EmperorPenguin/src/bound/BoundType.penguin`
exclude mutability), so `List<mut RFoo>` and `List<RFoo>` share ONE specialization whose member
signatures were bound with the first type argument seen. With `List<RFoo>` first, `at()` returns
`Option<RFoo>` for both lists and `lm.at(0).some.setVal(20)` is rejected with "Cannot call method
'setVal' with 'mut this' on an immutable binding". Companion negative case (the other order, which
leaks writability into `List<RFoo>`): ImmutableArgElementViewNotUpgradedByMutArg.md. Both should turn
green once EmperorPenguin's specialization identity includes type-argument mutability (BabyPenguin
already derives the element view from the use site).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo { val: mut i64 = 0; tag: string = ""; fun new(mut this, v: i64) { this.val = v; } fun setVal(mut this, v: i64) { this.val = v; } fun getVal(this) -> i64 { return this.val; } }
initial {
    let lf : mut _utils.List<RFoo> = new _utils.List<RFoo>();
    let lm : mut _utils.List<mut RFoo> = new _utils.List<mut RFoo>();
    lm.push(new RFoo(2));
    lm.at(0).some.setVal(20);
    println(cast<string>(lm.at(0).some.getVal()));
}
```

## Compile
Args: `${PENGUIN_ROOT}/EmperorPenguin/src/utils.penguin`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `20
`
ExpectedStderr: DISCARD
