# MetaAutoStdJson
## Description
Milestone R4 test: consumes `libemperorpenguin-std.penguin-lib` via `--lib` (same pattern as `MetaSrcWithStdJsonSpecializingGate.md`) and has a `#fun` parse a JSON document with `std.JsonReader` and populate a `std.HashMap<string, i64>` at compile time, splicing the parsed values into the final program. Verifies `utils.penguin` base-source deduplication and full `std` dynlib interop inside unit B. Pass3-only (dynlib + meta JIT).

## Apply To
* EmperorPenguin Pass3

## Test Code
```
#fun parse_config_summary() -> string {
    let json_text: string = "{\"name\":\"emperor\",\"port\":8080,\"ok\":true}";
    let mut reader = new std.JsonReader(json_text);
    let doc: std.JsonValue = reader.parse();
    let name: string = doc.get("name").some.as_string();
    let port: i64 = doc.get("port").some.as_i64();
    let ok: bool = doc.get("ok").some.as_bool();
    let mut scores = new std.HashMap<string, i64>();
    scores.put(name, port + 1);
    let ok_s: string = if (ok) { "yes" } else { "no" };
    return name + ":" + cast<string>(port) + ":" + ok_s + ":" + cast<string>(scores.get(name).some);
}

initial {
    println(#parse_config_summary());
}
```

## Compile
Args: `--lib build/bootstrap/pass4.d/libemperorpenguin-std.penguin-lib`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `emperor:8080:yes:8081
`
ExpectedStderr: DISCARD
