# NestedNamespaceInterfaceDispatch
## Description
A class declared inside a NESTED namespace (`namespace outer { namespace inner { class ... } }`)
dispatches its interface method through the interface type: the class metadata must carry the
`impl`'s vtable entry, so the virtual call resolves the impl slot.

Regression guard for the F5 root cause: `IfaceLayoutPass.find_matching_ast_child`
(EmperorPenguin/src/bound/SemanticIfaceLayout.penguin) walked a namespace's AST/bound children
without a `namespace_def` branch, so `build_vtables_for_def`'s recursion stopped at the FIRST
namespace level. Every class/enum/interface inside a nested namespace therefore never had its own
interface vtables built — its metadata's interface_map only carried entries merged from the
interfaces' own nested impls (e.g. IReferenceType), not the class's interface slot. `std.io`
(`namespace std { namespace io { ... } }`) is the stdlib instance of this shape; the same program
with a single-level namespace always dispatched correctly.

This is an EmperorPenguin-only behavior: BabyPenguin does not resolve nested namespace qualification
(`mut outer.inner.Widget`), hence no BabyPenguin in Apply To.

## Apply To
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
interface IThing {
    fun get(mut this) -> i64;
}

namespace outer {
    namespace inner {
        class Widget {
            impl IThing {
                fun get(mut this) -> i64 { return 42; }
            }
        }
    }
}

initial {
    let w : mut outer.inner.Widget = new outer.inner.Widget();
    let t : mut IThing = w;
    println(cast<string>(t.get()));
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
ExpectedStdout: EQUALS `42
`
ExpectedStderr: DISCARD
