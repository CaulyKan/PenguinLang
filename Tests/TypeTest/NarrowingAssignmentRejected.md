# NarrowingAssignmentRejected

## Description
An integer WIDENING is implicit, a narrowing is not: an `i64` variable cannot initialize an `i32` variable (`let x : i32 = big;`). BabyPenguin rejects. EmperorPenguin compiles it and silently truncates the value (7000000000 reads back as -1589934592).

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin — captured 2026-11-25 during F2a acceptance of the mutability follow-up round; pre-existing, not introduced by it). Root cause: EmperorPenguin has NO general type-compatibility check when a value is bound or stored: the `let` binder only checks function-typed initializers against the declared type (`SemanticBindBodies.penguin`, the `let`-declaration binding — the `decl_type.kind is TypeKind.FunctionKind` gate), and assignment statements / field writes never call `can_implicitly_cast` at all. Only function arguments and return types are checked. So a value of an unrelated type is accepted and later read with the wrong layout (garbage, silent truncation). Should turn green once EmperorPenguin checks type compatibility at `let` declarations, assignment statements and field writes.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let big : i64 = 7000000000;
    let x : i32 = big;
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
