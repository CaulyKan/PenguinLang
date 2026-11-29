# StdHashMapIterMutImmutableValueRejected
## Description
R1 (F3-B): `std.HashMap<K, V>`'s `iter_mut()` yields `KeyValuePairIterator<K, V>`, whose last type
argument is V. `HashMap<string, RFoo>` has an immutable VALUE type, so `m.iter_mut()` must be rejected
with E_TYPE_MISMATCH even though the map binding is mutable. Pass3-only (hashmap.penguin lives in the
bootstrap-passed stdlib).

## Apply To
* EmperorPenguin Pass3

## Test Code
```
class RFoo { val: mut i64 = 0; tag: string = ""; fun new(mut this, v: i64) { this.val = v; } fun getVal(this) -> i64 { return this.val; } }
initial {
    let mut m = new std.HashMap<string, RFoo>();
    m.put("a", new RFoo(1));
    let it = m.iter_mut();
}
```

## Compile
Args: `EmperorPenguin/std/penguin/hashmap.penguin EmperorPenguin/std/penguin/vector.penguin`
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: CONTAINS `iter_mut requires a mutable element type`
