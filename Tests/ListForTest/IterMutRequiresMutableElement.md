# IterMutRequiresMutableElement
## Description
R1 (F3-B): `iter_mut()` is callable only when the iterator's ELEMENT type is mutable. `_utils.List<RFoo>`
holds immutable element views over a REFERENCE class (RFoo has a `string` field, so it is a reference
class on both compilers), so `lf.iter_mut()` must be rejected with E_TYPE_MISMATCH and a hint to use a
container of `mut T` or `iter()`. The receiver binding here IS mutable (`let lf : mut ...`) to prove the
judgment is on the element type, not on the container's own mutability.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class RFoo { val: mut i64 = 0; tag: string = ""; fun new(mut this, v: i64) { this.val = v; } fun getVal(this) -> i64 { return this.val; } }
initial {
    let lf : mut _utils.List<RFoo> = new _utils.List<RFoo>();
    lf.push(new RFoo(1));
    let it = lf.iter_mut();
}
```

## Compile
Args: `${PENGUIN_ROOT}/EmperorPenguin/src/utils.penguin`
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: CONTAINS `iter_mut requires a mutable element type`
