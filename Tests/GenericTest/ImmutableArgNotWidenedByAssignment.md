# ImmutableArgNotWidenedByAssignment

## Description
`List<RFoo>` and `List<mut RFoo>` are two different types. Assigning a list whose ELEMENT TYPE is
immutable to a `List<mut RFoo>` slot must be rejected: it would hand out mutable views of elements that
were declared immutable — the same immut→mut upgrade that `let b : mut RFoo = f;` rejects, one level
down inside the type argument. Dropping mutability the other way (`List<mut RFoo>` → `List<RFoo>`)
and widening a VALUE-type argument (`List<i64>` → `List<mut i64>`, elements are copies) stay legal —
see MutableArgDroppedByAssignment.md and ValueArgWidenedByAssignment.md.

RED SENTINEL (known-broken on ALL compilers today — captured 2026-11-24 during the mutability
follow-up round; pre-existing, not introduced by it). The assignment compiles on BabyPenguin and on
EmperorPenguin Pass2/Pass3 (exit 0); with a following `lm.at(0).some.setVal(9)` BabyPenguin really
mutates the element (prints 9). Root cause: neither compiler applies the immut→mut rule to generic
type arguments — BabyPenguin's `IType.CanImplicitlyCastTo` (BabyPenguin/Type/IType.cs) compares the
structure with mutability stripped and only checks the top-level mutability; EmperorPenguin's
`is_same_type` (EmperorPenguin/src/bound/BoundType.penguin) never compares type-argument mutability
either. Should turn green everywhere once type-argument mutability takes part in assignability
(planned as part of the derived-view unification round).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo { val: mut i64 = 0; tag: string = ""; fun new(mut this, v: i64) { this.val = v; } fun setVal(mut this, v: i64) { this.val = v; } fun getVal(this) -> i64 { return this.val; } }
initial {
    let lf : mut _utils.List<RFoo> = new _utils.List<RFoo>();
    let lm : _utils.List<mut RFoo> = lf;
}
```

## Compile
Args: `${PENGUIN_ROOT}/EmperorPenguin/src/utils.penguin`
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
