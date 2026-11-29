# LetInitializerEnumFromClassRejected

## Description
A class object cannot initialize an enum-typed variable (`let c : Color = a;`). BabyPenguin rejects.

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin — captured 2026-11-25 during F2a acceptance of the mutability follow-up round; pre-existing, not introduced by it). Root cause: EmperorPenguin has NO general type-compatibility check when a value is bound or stored: the `let` binder only checks function-typed initializers against the declared type (`SemanticBindBodies.penguin`, the `let`-declaration binding — the `decl_type.kind is TypeKind.FunctionKind` gate), and assignment statements / field writes never call `can_implicitly_cast` at all. Only function arguments and return types are checked. So a value of an unrelated type is accepted and later read with the wrong layout (garbage, silent truncation). Should turn green once EmperorPenguin checks type compatibility at `let` declarations, assignment statements and field writes.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
enum Color { red; green; }
class A { x: i64 = 0; tag: string = "a"; }
initial {
    let a : A = new A();
    let c : Color = a;
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
