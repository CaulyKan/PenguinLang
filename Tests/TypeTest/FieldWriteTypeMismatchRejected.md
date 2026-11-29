# FieldWriteTypeMismatchRejected

## Description
A field write must reject a value of an unrelated type: a string cannot be stored into an `i64` field. BabyPenguin rejects with `Cant assign type string to type mut i64`.

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin — captured 2026-11-25 during F2a acceptance of the mutability follow-up round; pre-existing, not introduced by it). Root cause: EmperorPenguin has NO general type-compatibility check when a value is bound or stored: the `let` binder only checks function-typed initializers against the declared type (`SemanticBindBodies.penguin`, the `let`-declaration binding — the `decl_type.kind is TypeKind.FunctionKind` gate), and assignment statements / field writes never call `can_implicitly_cast` at all. Only function arguments and return types are checked. So a value of an unrelated type is accepted and later read with the wrong layout (garbage, silent truncation). Should turn green once EmperorPenguin checks type compatibility at `let` declarations, assignment statements and field writes.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class A { x: mut i64 = 0; }
initial {
    let a : mut A = new A();
    a.x = "text";
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
