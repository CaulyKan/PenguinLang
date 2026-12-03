# MetaFunSameShortNameInTwoNamespaces
## Description
Regression test for C2 (meta-engine-refactor.md §1.1 C2): two distinct namespaces (`ns_a` and `ns_b`) each define a `#fun` with the same short name `helper`, and each namespace calls `#helper()` inside its own function.

Verified behavior: `ns_a.get_a()` resolves `ns_a.helper` (-> 10) and `ns_b.get_b()` resolves `ns_b.helper` (-> 20), printing `a=10` and `b=20`.

Fixed in R2: `SemanticMetaRewrite.collect_meta_function_defs_ns` and `SemanticBuildScopes.bind_meta_function_def` deduplicate by canonical `full_name`, `SemanticBindMetaCalls.find_meta_function_in_scope` / `find_meta_function_in_ns` resolve `#fun` calls with enclosing-namespace and `using`-import awareness, `MetaCallerStub` / `MetaUnitBuilder` key `compiled_names` / `compiling_meta_names` / `stub_keys` by `full_name`, and `MetaFunSynth` wraps namespaced `#fun`s in their enclosing namespace with unique `__meta_entry_<sanitized full_name>` JIT entry points (emitting bare top-level forwarders only when the short name is unambiguous). Requires native Pass2/Pass3 (meta JIT).

## Apply To
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
namespace ns_a {
    #fun helper() -> i64 { return 10; }
    fun get_a() -> i64 { return #helper(); }
}

namespace ns_b {
    #fun helper() -> i64 { return 20; }
    fun get_b() -> i64 { return #helper(); }
}

initial {
    println("a=" + cast<string>(ns_a.get_a()));
    println("b=" + cast<string>(ns_b.get_b()));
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
ExpectedStdout: EQUALS `a=10
b=20
`
ExpectedStderr: DISCARD
