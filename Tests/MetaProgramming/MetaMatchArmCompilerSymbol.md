# MetaMatchArmCompilerSymbol
## Description
Inside a `#fun` JIT-compiled by the native meta engine, calling the injected `compiler()` symbol DIRECTLY inside a match arm body must resolve. This was the m7 red sentinel for the arm-body symbol loss: the unit-B synthesis pre-walk (MetaEngine.rewrite_meta_calls_in_expr) rewrote `compiler()` (and `#defined`/`#error`/cross-`#fun` calls) in every expression kind it knew — if/else blocks, code blocks, calls, ... — but had NO match_expr case, so match scrutinee/guards/arm bodies fell through the leaf passthrough unvisited; the bare `compiler()` call then failed unit-B binding with "Cannot resolve symbol 'compiler'" (the same call in a plain if/else block resolved fine because if_expr was handled — the binding-time match→if/else rewrite itself was blameless). Fixed by adding match_expr (and try_bind) cases to the pre-walk in EmperorPenguin/src/meta/MetaEngine.penguin: arm guards/bodies are rewritten while the tree is still a match. The "=" arm wins here so the guarded compiler().error arm is not even taken — resolution must succeed regardless of runtime reachability. Verified on Pass2/Pass3 (the meta JIT runs only in native passes).

## Apply To
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
#fun probe_cmp(op: string) -> string {
    return match (op) {
        "=" | "==" => "==";
        _ => { compiler().error("bad op: " + op); "??" };
    };
}
initial {
    let s: string = #probe_go();
    println(s);
}
#fun probe_go() -> string {
    return probe_cmp("=");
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
ExpectedStdout: EQUALS `==
`
ExpectedStderr: DISCARD
