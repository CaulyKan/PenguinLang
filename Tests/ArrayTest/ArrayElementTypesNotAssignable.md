# ArrayElementTypesNotAssignable

## Description
`array<i64>` and `array<i32>` are different types: an assignment between arrays whose ELEMENT TYPES
differ must be rejected. Accepting it reinterprets the storage with the wrong stride — an i64 array
stores each element in 8 bytes, so reading it as i32 yields the value's low half, then zero, then the
next element's low half (a 3-element fill of 7 reads back as 7, 0, 7).

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin — captured
2026-11-24 during the mutability follow-up round's test expansion; pre-existing, not introduced by
it). BabyPenguin rejects with `Cant assign type 'mut array<i64>' to type '!mut array<i32>'`. Root
cause: EmperorPenguin performs no element-type compatibility check for array-typed values in a `let`
with an explicit annotation (EmperorPenguin/src/bound/SemanticBindBodies.penguin, the
`let`-declaration binding; array types never reach an `is_same_type`/`can_implicitly_cast`
rejection). `array<i64>` → `array<i8>` is accepted as well. Should turn green once array element
types take part in assignment compatibility. Related: `ImmutableArrayRead.md` and
`NestedArrayDefaultImmutable.md` are red on EmperorPenguin for the same reason — there the
`array<i64>` comes from `create_array(3, 7)`, where EmperorPenguin infers the integer literal as i64
while BabyPenguin types it i32.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let f : i64 = 7;
    let b : mut array<i64> = create_array(2, f);
    let c : array<i32> = b;
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: CONTAINS `E_TYPE_MISMATCH`
