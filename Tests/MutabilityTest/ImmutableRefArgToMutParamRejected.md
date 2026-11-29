# ImmutableRefArgToMutParamRejected

## Description
Passing an IMMUTABLE reference-typed value to a `mut` reference parameter must be rejected: the
callee would mutate an object the caller holds immutably (`bump_it(c)` bumps `c`).

The argument mutability rule (F2d) is the assignment rule applied at every call boundary — direct
calls, method-call arguments, function-value calls, constructor arguments and spawned `async` call
arguments. An argument whose type is explicitly immutable may not be passed to a parameter declared
`mut`, unless the argument is a DEEP value type (a copy cannot reach a shared object). Dropping
mutability (`mut` argument to a non-`mut` parameter) is always allowed, and an argument type with
no explicit flavor (auto) is never rejected. Both compilers report `E_MUTABILITY` with the callee
and argument index; the message suggests declaring the argument as a `mut` binding first.
Implemented in BabyPenguin's `convertParams`
(BabyPenguin/SemanticInterface/ICodeContainer.cs, `CheckArgumentMutability`) and EmperorPenguin's
`check_argument_types` / `check_fun_value_args` / constructor argument check
(EmperorPenguin/src/bound/SemanticBindExprCall.penguin,
EmperorPenguin/src/bound/SemanticBindExprCastNew.penguin), both consulting the deep value-type
predicate shared with the type-argument rule.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class Counter { n: i32 = 0; tag: string = ""; fun bump(mut this) { this.n = this.n + 1; } }
fun bump_it(c: mut Counter) { c.bump(); }
initial {
    let c : Counter = new Counter();
    bump_it(c);
}
```

## Compile
Args: ``
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
