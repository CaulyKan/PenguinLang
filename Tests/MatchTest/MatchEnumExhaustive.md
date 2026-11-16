# MatchEnumExhaustive
## Description
match over an enum with every variant covered by a distinct arm shape: no-payload variant, bool-payload variant (nested if-expression body), i64 and double payloads. The match is used as an expression (`return match ...`) and dispatches all four variants.

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
enum JsonValue { json_null; json_bool: bool; json_int: i64; json_float: double; }
fun describe(v: JsonValue) -> string {
    return match (v) {
        json_null     => "null";
        json_bool(b)  => if (b) { "yes" } else { "no" };
        json_int(n)   => "i" + cast<string>(n);
        json_float(x) => "f" + cast<string>(x);
    };
}
initial {
    println(describe(new JsonValue.json_null()));
    println(describe(new JsonValue.json_bool(true)));
    println(describe(new JsonValue.json_bool(false)));
    println(describe(new JsonValue.json_int(42)));
    println(describe(new JsonValue.json_float(1.5)));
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
ExpectedStdout: EQUALS `null
yes
no
i42
f1.5
`
ExpectedStderr: DISCARD
