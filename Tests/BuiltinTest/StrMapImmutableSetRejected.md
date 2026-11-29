# StrMapImmutableSetRejected
## Description
Negative (compile): `_utils.StrMap.set` requires a mutable view of the map.
Since the M2 cleanup (EmperorPenguin/src/utils.penguin) and the M3 BP mirror
(BabyPenguin/Utils.penguin), `set`/`rehash` take `mut this` — inserting is a
logical state change, and the old "immutable receiver writing mut fields"
compromise is gone. An immutable binding of a StrMap (`let m: StrMap<i64>`,
initialized from a fresh `new` via the mut-to-immutable initialization
demotion) must therefore FAIL to compile when `set` is called on it. Readers
(`get`/`get_opt`/`keys`/`size`/`hash`) stay on the immutable receiver — the
mut-holding write path is locked by StrMapKeysInsertionOrder.

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1 (SKIP if 'EmperorPenguin Pass2' PASS)
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
    initial {
        let m: _utils.StrMap<i64> = new _utils.StrMap<i64>();
        m.set("a", 1);
    }
```

## Compile
Args: `${PENGUIN_ROOT}/EmperorPenguin/src/utils.penguin`
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
