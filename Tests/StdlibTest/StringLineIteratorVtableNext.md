# StringLineIteratorVtableNext

## Description
Holding a `std.io.StringLineIterator` through the `__builtin.IIterator<string>` it implements and
calling `next()` through that interface must dispatch to the impl method and return the first line.

Fixed 2026-11-28 (F5). Root cause was NOT specific to `StringLineIterator`: it lived in
`IfaceLayoutPass.find_matching_ast_child` (`EmperorPenguin/src/bound/SemanticIfaceLayout.penguin`),
whose AST-to-bound child walk had branches for function / class / interface / enum / impl-for /
initial / global — but none for `namespace_def`. `build_vtables_for_def`'s namespace recursion
therefore stopped at the FIRST namespace level, so every class/enum/interface inside a NESTED
namespace never had its own interface vtables built in pass 6 phase 1. `std.io` is
`namespace std { namespace io { ... } }`, exactly that shape: the class metadata's interface map
only carried the `IReferenceType` entry that pass 6 phase 2 merges from `IIterator`'s own nested
`impl IReferenceType` — the `impl __builtin.IIterator<string>` edge was never turned into an
`IIterator` vtable, so the interface-typed `next()` read a bad slot (exit 139). Adding the
`namespace_def` branch (name-matched, mirroring the same branch in ResolveTypes / BindBodies) makes
the walk recurse and the vtable reaches the metadata; the differential repro
(`namespace my { namespace deep { class ... impl ... } }`) confirms the general rule, and
Tests/NamespaceTest/NestedNamespaceInterfaceDispatch.md pins it for user code. The direct `next()`
call and the for-in desugar (which keeps the concrete type) always worked.

## Apply To
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
initial {
    let sl : mut std.io.StringLineIterator = std.io.split_lines("x\ny\n");
    let slif : mut __builtin.IIterator<string> = sl;
    println(slif.next().some);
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
ExpectedStdout: EQUALS `x
`
ExpectedStderr: DISCARD
