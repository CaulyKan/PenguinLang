# ListForMutableLoopVarOverImmutableRefElementRejected

## Description
`for (let x : mut RFoo in lf)` where `lf : _utils.List<RFoo>` (element type IMMUTABLE, RFoo a
REFERENCE type) must be rejected: the loop desugars to `lf.iter()`, whose elements are immutable
views, and binding one to a mutable loop variable would mutate an element of an immutable-element
list. A mutable loop variable needs either mutable elements (`List<mut RFoo>`) or an explicit
`lf.iter_mut()`; with VALUE-type elements a mutable loop variable stays legal (it is a mutable copy).

RED SENTINEL (known-broken on ALL compilers today — captured 2026-11-24 during the mutability
follow-up round; pre-existing, not introduced by it). Both compilers compile the program (exit 0), and
with a print afterwards the mutation is visible (the element reads 99). Root cause: neither for-in
desugar checks the loop variable against the element type — EmperorPenguin's for-in desugaring
(EmperorPenguin/src/bound/SemanticBindBodies.penguin) declares the annotated loop-variable type as
authoritative with no compatibility check; BabyPenguin's (BabyPenguin/SemanticInterface/ICodeContainer.cs)
writes the element straight into the loop variable at the IR level, bypassing the assignment checks.
Today the loop even selects `iter_mut()`, because the loop variable is mutable. Should turn green
everywhere once the for loop always desugars to `iter()` and checks a mutable loop variable against
the element type's value/reference kind (planned in the iterator round).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo { val: mut i64 = 0; tag: string = ""; fun new(mut this, v: i64) { this.val = v; } fun setVal(mut this, v: i64) { this.val = v; } fun getVal(this) -> i64 { return this.val; } }
initial {
    let lf : mut _utils.List<RFoo> = new _utils.List<RFoo>();
    lf.push(new RFoo(1));
    for (let x : mut RFoo in lf) {
        x.setVal(99);
    }
}
```

## Compile
Args: `${PENGUIN_ROOT}/EmperorPenguin/src/utils.penguin`
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
