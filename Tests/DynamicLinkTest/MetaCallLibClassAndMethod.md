# MetaCallLibClassAndMethod
## Description
Milestone R4 test: a `.penguin-lib` exports a reference class (`Widget`), a value class (`Vec2` implementing `ICopy<Vec2>`), an enum with payload (`Shape`), an interface (`IDescriber`), and a helper taking `IDescriber` for virtual dispatch. The consumer's `#fun` instantiates all of them, invokes concrete methods and virtual interface dispatch at compile time, and splices the formatted result. Pass3-only (dynlib + meta JIT).

## Apply To
* EmperorPenguin Pass3

## Test Code
```
namespace mlib_cls {
    export interface IDescriber {
        fun describe(this) -> string;
    }

    export class Vec2 {
        impl __builtin.ICopy<Vec2>;
        x: i64 = 0;
        y: i64 = 0;

        fun new(mut this, x: i64, y: i64) {
            this.x = x;
            this.y = y;
        }

        fun sum(this) -> i64 {
            return this.x + this.y;
        }
    }

    export class Widget {
        impl __builtin.IReferenceType;
        tag: string = "";
        weight: i64 = 0;

        fun new(mut this, tag: string, weight: i64) {
            this.tag = tag;
            this.weight = weight;
        }

        fun bump(mut this, delta: i64) -> i64 {
            this.weight = this.weight + delta;
            return this.weight;
        }

        impl IDescriber {
            fun describe(this) -> string {
                return "widget:" + this.tag + ":" + cast<string>(this.weight);
            }
        }
    }

    export enum Shape {
        circle: i64;
        rect: Vec2;

        fun measure(this) -> i64 {
            if (this is Shape.circle) {
                return this.circle * 2;
            }
            if (this is Shape.rect) {
                return this.rect.x * this.rect.y;
            }
            return 0;
        }
    }

    export fun render(d: IDescriber) -> string {
        return "[" + d.describe() + "]";
    }
}
```
## Build 1
Kind: lib
Name: mlib_cls.penguin-lib
Args: ``
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Test Code
```
#fun build_summary() -> string {
    let v: mlib_cls.Vec2 = new mlib_cls.Vec2(3, 4);
    let w: mut mlib_cls.Widget = new mlib_cls.Widget("gear", 10);
    let w2: i64 = w.bump(5);
    let desc: string = mlib_cls.render(w);
    let s1: mlib_cls.Shape = new mlib_cls.Shape.circle(6);
    let s2: mlib_cls.Shape = new mlib_cls.Shape.rect(v);
    return "v=" + cast<string>(v.sum())
        + "|w=" + cast<string>(w2)
        + "|d=" + desc
        + "|c=" + cast<string>(s1.measure())
        + "|r=" + cast<string>(s2.measure());
}

initial {
    println(#build_summary());
}
```
## Build 2
Args: `--lib ${WORKDIR}/mlib_cls.penguin-lib`
Env: ``
ExpectedExitCode: 0
ExpectedStdout: DISCARD
ExpectedStderr: DISCARD

## Run
Args: ``
Env: ``
Stdin: ``
ExpectedExitCode: 0
ExpectedStdout: EQUALS `v=7|w=15|d=[widget:gear:15]|c=12|r=12
`
ExpectedStderr: DISCARD
