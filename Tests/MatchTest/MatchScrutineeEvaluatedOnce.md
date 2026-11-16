# MatchScrutineeEvaluatedOnce
## Description
The scrutinee is evaluated exactly ONCE (memoized into a hidden temp) no matter how many arms reference it — both in statement position and value position.

## Apply To
* BabyPenguin
* BabyPenguin CS
* EmperorPenguin Pass1
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
fun side(tag: string) -> i64 {
    println("eval:" + tag);
    return 3;
}
initial {
    match (side("a")) {
        1 => println("one");
        3 => println("three");
        _ => println("other");
    };
    let r : i64 = match (side("b")) {
        3 => 30;
        _ => 0;
    };
    println(cast<string>(r));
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
ExpectedStdout: EQUALS `eval:a
three
eval:b
30
`
ExpectedStderr: DISCARD
