# StdHashMapPairKeyNotWritable
## Description
R4 (F3-B): a `KeyValuePair`'s KEY is read-only — iterating a map must never let the consumer rewrite the
index it iterates over. Writing `p.key` on a pair yielded by `HashMap<K, mut V>.iter_mut()` must be a
compile error (the value type is mutable, the key is not). Pass3-only (hashmap.penguin lives in the
bootstrap-passed stdlib).

## Apply To
* EmperorPenguin Pass3

## Test Code
```
class RFoo { val: mut i64 = 0; tag: string = ""; fun new(mut this, v: i64) { this.val = v; } fun getVal(this) -> i64 { return this.val; } fun setVal(mut this, v: i64) { this.val = v; } }
initial {
    let mut m = new std.HashMap<string, mut RFoo>();
    m.put("a", new RFoo(1));
    for (let p in m.iter_mut()) {
        p.key = "b";
    }
}
```

## Compile
Args: `EmperorPenguin/std/penguin/hashmap.penguin EmperorPenguin/std/penguin/vector.penguin`
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: CONTAINS `Cannot assign to field 'key' (field is immutable)`
