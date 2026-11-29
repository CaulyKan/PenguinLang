# CharGlobalInitializer

## Description
A `char` global with a literal initializer keeps its value: `let g : char = 'A';` must read back
`A` in every function (the static global is emitted with its initializer, not zeroed).

Fixed 2026-11-28 (F5). Root cause was in `EmperorPenguin/src/llvm/LLVMGlobals.penguin`'s
static-global emission: it had branches for int / float / bool / string / ptr initializers, and a
char global's IR type is the spelling `"char"` (emitted as LLVM `i32`) — neither `is_int_type` nor
`is_float_type` matches it, so the initializer fell through to the generic `zeroinitializer` arm and
the program printed the NUL character. The emission now has a dedicated `char` branch: the char
literal already reaches the IR as its code point (`"65"`), which is valid `i32` constant syntax.
The type predicates stay unchanged (is_int_type also drives arithmetic emission, where char is not
an integer).

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
let g : char = 'A';
initial {
    println(cast<string>(g));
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
ExpectedStdout: EQUALS `A
`
ExpectedStderr: DISCARD
