# LiteralOutOfRangeForSignedByteRejected

## Description
An integer literal that does not fit the declared integer type must be rejected: 200 is outside `i8` (-128..127).

RED SENTINEL (known-broken on ALL THREE compilers today — captured 2026-11-25; pre-existing). Both accept the program. BabyPenguin types the literal by the smallest type that holds it, so 200 becomes `u8`, and a `u8` is then considered castable to `i8` — its range check only looks at the literal'\''s own type, never at the destination'\''s range. EmperorPenguin has no range check at all. Should turn green everywhere once the rule is «the literal'\''s VALUE must fit the destination type» on both compilers.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let x : i8 = 200;
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
