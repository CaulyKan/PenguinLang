# IntegerLiteralWidensWhenAnnotated

## Description
An annotated slot takes an integer literal BY VALUE regardless of the literal's i32 default: `let x : u8 = 5;` (narrower than i32) and `let y : i64 = 5;` (wider) are both legal, and each stores the value in the declared type. The same holds for a narrow field, a narrow return slot and a narrow parameter.

## Apply To
* BabyPenguin
* EmperorPenguin Pass2
* EmperorPenguin Pass3

## Test Code
```
class Holder {
    small : u8 = 7;
}

fun take_u8(v: u8) -> u64 { return cast<u64>(v); }
fun give_i8() -> i8 { return -3; }

initial {
    let x : u8 = 5;
    let y : i64 = 5;
    println(x);
    println(y);
    let h : mut Holder = new Holder();
    println(h.small);
    println(take_u8(9));
    println(give_i8());
    let big : i64 = 7000000000;
    println(big);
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
ExpectedStdout: EQUALS `5
5
7
9
-3
7000000000
`
ExpectedStderr: DISCARD
