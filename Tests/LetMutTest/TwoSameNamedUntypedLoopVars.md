# TwoSameNamedUntypedLoopVars

## Description
Two for-in loops in one function that reuse the SAME UNTYPED loop-variable name (`for (let m in ...)`
twice) must compile: each loop declares its own binding in its own body scope, and the untyped
variable takes the iterator's element type.

RED SENTINEL on BabyPenguin (captured 2026-11-28 during the F3-B iterator round, pre-existing — it
reproduces on the released `build/linux/baby_penguin` built before that round). BabyPenguin reports
`error[E_TYPE_INFERENCE]: Variable 'm' type was not inferred` on the FIRST loop. Root cause: the
for-in desugar resolves the untyped loop variable with
`Model.ResolveShortSymbol(decl.Name, scope: this, expressionScopeId: decl.ScopeId)`
(`BabyPenguin/SemanticInterface/ICodeContainer.cs`, the `decl.TypeSpecifier == null` branch) and only
writes the inferred element type when the resolved symbol is the loop's own `VariableSymbol`. With a
later same-named loop variable the lookup returns the wrong symbol, the first one keeps an uninferred
type, and the type-inference completion check throws. This is the SAME family as
`BasicTest/CallBeforeLaterSameNamedLocal` — BabyPenguin resolves a name against a later
same-named local instead of respecting declaration order/scopes; that family is parked outside this
round. Should turn green together with it once a name is not shadowed before its declaration point.

EmperorPenguin is expected to compile this program (its for-in desugar creates the loop symbol
directly, no name lookup) — PASS on Pass2/Pass3.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let a : mut _utils.List<i64> = new _utils.List<i64>();
    a.push(1);
    for (let m in a) { print(cast<string>(m)); }
    for (let m in a) { print(cast<string>(m)); }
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
ExpectedStdout: EQUALS `11`
ExpectedStderr: DISCARD
