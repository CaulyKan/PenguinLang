# MetaCallNativeLibNotFound
## Description
Milestone R5 negative test: passing a nonexistent native library path via `--meta-lib` fails loudly at compile time with a non-zero exit code when the JIT session initializes for `#fun`. Pass3-only.

## Apply To
* EmperorPenguin Pass3

## Test Code
```
#fun answer() -> i64 {
    return 42;
}

initial {
    println(cast<string>(#answer()));
}
```
## Compile
Args: `--meta-lib /nonexistent/penguin_missing_native.so`
Env: ``
ExpectedExitCode: NONZERO
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD
