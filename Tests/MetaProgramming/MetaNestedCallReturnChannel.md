# MetaNestedCallReturnChannel
## Description
Safety-net test for C1 (meta-engine-refactor.md §1.1 C1): exercises deeply nested JIT -> host -> JIT meta invocations sharing the host return channels (`active_type_result`, `active_string_result`, `pending_specialize_*`, `specializing_active_slots`).

`#emit_outer()` splices `new Outer<1>()` during Pass 8 (so `Outer<1>` is not seen by the Pass 3 monomorphization fixpoint). On Pass3, binding `new Outer<1>()` routes through `_template_Outer` (JIT) -> `penguin_meta_specialize` (host) -> `ensure_specialized_type("Outer", [1])`, which while `_template_Outer` is still active on the stack invokes:
- `#specializing Outer<N>` (`__specializing_Outer_3` JIT callback calling `gate_check(N)`),
- nested specialization of `Inner<N>` (`#pick_type(1)` writing `active_type_result` and `#make_tag(1)` writing `active_string_result`), and
- `Outer<1>`'s own `#make_tag(11)` (writing `active_string_result`).

Empirical status on current Pass2/Pass3: **PASSES** (`tag-11:tag-1:77`). Why C1 does not currently crash or corrupt here: each caller-stub stores into `@emperor_active_*_result` on its exit edge immediately before `ret i64 0` and the host reads the global on the next statement (LIFO order), and `penguin_meta_specialize` passes `pending_specialize_*` by argument into `ensure_specialized_type` before recursing. C1 remains a structural/latent hazard of the single-slot globals; this test locks in nested JIT -> host -> JIT correctness across R1/R2 when those globals are replaced by `MetaHostContext` stack + handle-returning `penguin_meta_register_value`. Requires native Pass2/Pass3 (meta JIT).

## Apply To
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
interface ITag {
    fun tag(this) -> string;
}

#fun pick_type(n: i64) -> type {
    if (n == 1) { return #typeof(i64); }
    return #typeof(string);
}

#fun make_tag(n: i64) -> string {
    return "tag-" + cast<string>(n);
}

#fun gate_check(n: i64) -> bool {
    return n > 0;
}

#fun emit_outer() -> ast {
    return #compiler().create_expression("new Outer<1>()");
}

#template(N: i64)
class Inner {
    v: #pick_type(1) = 77;
    s: string = #make_tag(1);
}

#template(N: i64)
class Outer {
    inner: Inner<N> = new Inner<N>();
    label: string = #make_tag(11);
    impl IReferenceType;
}

#specializing Outer<N> {
    if (gate_check(N)) {
        impl ITag {
            fun tag(this) -> string { return this.label + ":" + this.inner.s; }
        }
    }
}

initial {
    let o = #emit_outer();
    let it: ITag = o;
    println(it.tag() + ":" + cast<string>(o.inner.v));
}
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
ExpectedStdout: EQUALS `tag-11:tag-1:77
`
ExpectedStderr: DISCARD
