# MetaUserSrcGlobalsGc
## Description
Regression test for C4 / F8 (meta-engine-refactor.md §1.1 C4, §2.6): a `--meta-src` fixture (`Tests/fixtures/meta_unit_b_globals.penguin`) defines globals with a string literal initializer (`meta_tag`) and a runtime function-call / reference-object initializer (`meta_holder = make_meta_holder()`). A `#fun` reads them, allocates garbage, triggers `__builtin.gc_collect()`, and reads them again to verify both initializers ran and both globals remain rooted across GC.

Fixed in R4: `LLVMEmitter` (`is_jit_module = true`) now emits `@__penguin_local_init_<tag>` (and per-lib `@__penguin_lib_init_<lib>`) to register global GC roots (`_emperor_gc_add_root` / `_emperor_gc_scan_add`), store string literal initializers, and invoke global `<init>` functions once per `MetaSession` right after loading unit B into the JIT. Requires native Pass3 (`--meta-src` + meta JIT).

## Apply To
* EmperorPenguin Pass3

## Test Code
```
#fun probe_globals() -> string {
    return meta_globals_fx.read_meta_globals();
}

initial {
    println(#probe_globals());
}
```

## Compile
Args: `Tests/fixtures/meta_unit_b_globals.penguin --meta-src Tests/fixtures/meta_unit_b_globals.penguin`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `meta-ok:boxed-ok|meta-ok:boxed-ok
`
ExpectedStderr: DISCARD
