# LetMutInferredLiftsImmutableReturn
## Description
`let mut a = ...` still INFERS a mutable binding (the initializer's mutability is not inherited as the binding's), so `push` works. Under the F7 store rule the INITIALIZER must also present a mutable view when it is a reference type, so the call result is explicitly re-viewed with `cast<mut _utils.List<i64>>(...)` — the list is fresh, the cast is the sanctioned escape hatch. Macro-generated code that relied on the old unconditional lift uses the same cast.

## Apply To
* BabyPenguin
* EmperorPenguin Pass1 (SKIP if 'EmperorPenguin Pass2' PASS)
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
    fun get_list() -> _utils.List<i64> {
        return new _utils.List<i64>();
    }
    initial {
        let mut a = cast<mut _utils.List<i64>>(get_list());
        a.push(7);
        println(cast<string>(a.size()));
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
ExpectedStdout: EQUALS `1
`
ExpectedStderr: DISCARD
