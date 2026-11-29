# UnsignedToFloatConversion

## Description
An unsigned integer widens implicitly to a floating type: `let u : u32 = 5; let f : f64 = u;` must
compile and print `5` (the same widening is legal at argument, return and field positions).
BabyPenguin's `implicitlyCastOrders` allows `u8/u16/u32/u64 -> float/double`; the explicit
`cast<f64>(u)` already works on EmperorPenguin (the LLVM layer emits `uitofp`).

Fixed 2026-11-28 (F5). Root cause was `EmperorPenguin/src/bound/BoundTypeRegistry.penguin`'s
`can_widen_primitive`: every unsigned source arm listed only the wider integers and `string` as
targets — the `F32`/`F64` targets that the signed arms all have were missing, so the
initialization was rejected with `E_TYPE_MISMATCH` (and the same widening at an argument / return /
field position with `E_CAST_INVALID`). The four unsigned arms (U8/U16/U32/U64) now list
`F32`/`F64`, matching BabyPenguin's `implicitlyCastOrders`. The emission half already handled the
conversion (`coerce_numeric` emits `uitofp` for an unsigned source), and explicit
`cast<f64>(u)` was already accepted. u64 -> f32/f64 keeps losing precision above 2^53 — the
language's existing behavior (BabyPenguin allows it too).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let u : u32 = 5;
    let f : f64 = u;
    println(cast<string>(f));
    let w : u8 = 7;
    println(cast<string>(widened(w)));
}
fun widened(x: f64) -> f64 { return x; }
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `5
7
`
ExpectedStderr: DISCARD
