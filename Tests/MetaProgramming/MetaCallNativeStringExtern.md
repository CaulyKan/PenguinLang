# MetaCallNativeStringExtern
## Description
Milestone R5 test: bare top-level `extern fun strlen(s: string) -> i64;` and `extern fun strstr(haystack: string, needle: string) -> string;` declared in the same `.penguin` file are auto-collected into `<meta_user_externs>` and called from `#fun` with `--meta-lib libc.so.6`, verifying both `string` -> `const char*` argument marshaling and `char*` -> GC `string` adopt-copy return marshaling inside the JIT. Pass3-only.

## Apply To
* EmperorPenguin Pass3

## Test Code
```
extern fun strlen(s: string) -> i64;
extern fun strstr(haystack: string, needle: string) -> string;

#fun baked_len(s: string) -> i64 {
    return strlen(s);
}

#fun baked_find(hay: string, needle: string) -> string {
    return strstr(hay, needle);
}

initial {
    println("len=" + cast<string>(#baked_len("penguin")));
    println("tail=" + #baked_find("hello penguin world", "penguin"));
}
```
## Compile
Args: `--meta-lib libc.so.6`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `len=7
tail=penguin world
`
ExpectedStderr: DISCARD
