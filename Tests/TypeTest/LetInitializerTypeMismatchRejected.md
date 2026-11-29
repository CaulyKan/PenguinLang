# LetInitializerTypeMismatchRejected

## Description
A `let` with a type annotation must reject an initializer whose type is neither the declared type nor implicitly convertible to it: an object of class `B` cannot initialize a variable of the unrelated class `A`. BabyPenguin rejects with `Cant assign type B to type A`.

RED SENTINEL (known-broken on EmperorPenguin Pass2/Pass3, correct on BabyPenguin — captured 2026-11-25 during F2a acceptance of the mutability follow-up round; pre-existing, not introduced by it). Root cause: EmperorPenguin has NO general type-compatibility check when a value is bound or stored: the `let` binder only checks function-typed initializers against the declared type (`SemanticBindBodies.penguin`, the `let`-declaration binding — the `decl_type.kind is TypeKind.FunctionKind` gate), and assignment statements / field writes never call `can_implicitly_cast` at all. Only function arguments and return types are checked. So a value of an unrelated type is accepted and later read with the wrong layout (garbage, silent truncation). Should turn green once EmperorPenguin checks type compatibility at `let` declarations, assignment statements and field writes.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class A { x: i64 = 0; tag: string = "a"; }
class B { y: i64 = 0; tag: string = "b"; }
initial {
    let b : B = new B();
    let a : A = b;
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
