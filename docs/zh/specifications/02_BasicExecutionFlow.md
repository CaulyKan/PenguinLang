# 基本执行流

本章定义 PenguinLang 的控制流：`if`、`while`、`for`、`match`、`try`/`catch` 及相关表达式形式。协程（`wait`、`async`）也属于执行流，但定义在[异步与时序模型](./09_AsyncAndTimingModel.md)。

`if`、`while` 与代码块**既是语句也是表达式**——块的值是其最后一个表达式。

## if / else

`if` 既可作语句也可作表达式。表达式位置的值是所执行分支的最后一个表达式：

```penguin
if (x > 0) { print("positive"); }
else if (x == 0) { print("zero"); }
else { print("negative"); }

let y : i32 = if (x == 1) { 2 } else { 3 };
```

条件必须是 `bool`。if 表达式的各分支类型必须兼容。

## while

`while` 也可作表达式；其值来自 `break <expr>;`：

```penguin
while (i < 10) { i += 1; }

let found : i64 = while (true) {
	if (at_end()) { break -1; }
	step();
};
```

接收 while 表达式值的绑定需要显式类型标注（不带标注的 `let mut z = while ...` 会被拒绝）。不带值的 `break` 产生 `void`。从不 break 的 while 表达式求值为 `void`。

## for

`for` 只有 for-in 形式——没有 C 风格的 `for(;;)`。循环变量可带类型标注。for 循环永远脱糖为 `iter()`（只读路径），绝不隐式调用 `iter_mut()`。要可变迭代，请自己写出迭代器：`for (let x : mut T in c.iter_mut())`。

```penguin
for (let i : i64 in range(0, 3)) {
	print(cast<string>(i));      // 012
}

for (let item in list) { ... }                      // 使用 iter()
for (let x : mut Foo in list.iter_mut()) { ... }    // 显式可变迭代器
```

可迭代对象脱糖为基于 `IIterator<T>.next() -> Option<T>` 的 `iter()`；已经是迭代器的表达式按原样使用。`let mut` 不能与显式类型组合——`for (let mut i : i64 in ...)` 是编译错误。

可变循环变量（`let x : mut T` / `let mut x`）按迭代的**元素类型**检查：元素是可变视图（`List<mut Foo>`、`array<mut Foo>`、产出 `mut Foo` 的迭代器）或是**值类型**（基元、枚举、值类——此时循环变量是可变副本）时合法；元素是不可变的**引用类型**时是编译错误，提示改用元素为 `mut T` 的容器或显式调用 `iter_mut()`。`iter_mut()` 本身只有在它返回的迭代器元素类型可变时才可调用，与容器绑定可不可变无关。

`range(start, end)` 产生标准整数迭代器（不含 end）。迭代器组合子（`map`/`filter`/`reduce`/`all`/`any`/`into`）在原生编译器上可用——见[函数](./04_Function.md)。

## break / continue / return

* `break;` / `break <expr>;` 退出包围循环（while 表达式带值）。
* `continue;` 跳到下一次循环迭代。
* `return;` / `return <expr>;` 退出当前函数。非 void 函数必须在所有路径返回（编译器检查）；函数体以表达式结尾时隐式返回该表达式。
* `initial` 块内，`return` 结束该例程。

循环外的 `break`/`continue` 与 return 值/类型不匹配都是编译错误。

## 块表达式

`{ ... }` 块是表达式，值是其最终表达式：

```penguin
fun foo() -> i32 {
	let x = { 1 };
	let y = if (x == 1) { 2 } else { 3 };
	let z = while (true) { break 4; };
	return x + y + z;             // 1 + 2 + 4
}
```

## try-bind

`if (let x := expr)` 绑定可选值的载荷，仅当其可读时执行循环体：

```penguin
initial {
	let a = new Option<i32>.some(42);
	if (let v := a.some) {
		print(cast<string>(v));   // 仅当 a 持有载荷时运行
	} else {
		print("none");
	}
}
```

允许可选类型标注：`if (let v : i32 := a.some)`。值不可读（`none` 情形）时运行 `else` 分支。绑定的表达式既可以读取局部变量，也可以读取全局 `Option`——模块级 `let a = new Option<i32>.some(42);` 之后 `if (let v := a.some)` 同样打印出载荷。

## try / catch

`panic(msg)` 抛出 `RuntimeError`；`try`/`catch` 捕获它：

```penguin
try {
	panic("boom");
} catch (e) {
	print(e.message);             // RuntimeError 有 .message 与 .code
}
```

catch 变量 `e` 是 `__builtin.RuntimeError` 值，含 `message: string` 与 `code: i64` 字段。未捕获的 panic 以非零退出码终止程序。运行时自身抛出的错误（通道关闭等）由同一机制捕获。

## match

`match` 对枚举或原始类型的值做带穷尽性（exhaustiveness）检查的分派——编译器核实各臂覆盖了每一种可能的值。与 `if` 一样，它既是语句也是表达式：

```penguin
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
    println(describe(new JsonValue.json_null()));      // null
    println(describe(new JsonValue.json_bool(true)));  // yes
    println(describe(new JsonValue.json_int(42)));     // i42
}
```

一般形状是 `match (scrutinee) { pattern [if (guard)] => body; ... }`——至少一个臂（arm，即一行 `pattern => body`），每个臂以 `;` 结束。被匹配表达式（scrutinee，即 match 所检查的表达式）必须是枚举类型，或数值、`bool`、`string`、`char` 类型；class 或接口类型的 scrutinee 是编译错误。

**scrutinee 只求值一次**——编译器把它存入一个隐藏的不可变临时变量，所有臂的条件与守卫都读它。scrutinee 中的副作用只发生一次；臂内对 scrutinee 来源（字段、局部变量）的写入不会改变各臂匹配到的值。

表达式位置上 match 的值是所执行臂的臂体；语句位置上值被丢弃，各臂体是 `void` 块是常态。

### 模式种类

| 模式 | 形式 | 语义 |
|---|---|---|
| 字面量 | `1`、`"abc"`、`true` | 与 scrutinee 用 `==` 比较（数值、`bool`、`string` scrutinee） |
| 变体（无载荷） | `none`、`JsonValue.json_null` | 同 `is` 检查；短名与完整路径是等价写法 |
| 变体（带载荷） | `some(v)`、`some(mut v)`、`some(_)` | 命中变体并把载荷绑定到 `v`；`_` 丢弃载荷；`mut v` 为可变绑定 |
| or | `on \| off`、`1 \| 2 \| 3` | 任一成员命中即命中——成员要么全是无载荷变体，要么全是字面量 |
| 通配符 | `_` | 恒命中，不绑定任何名字 |
| 裸绑定 | `t`、`mut t` | 恒命中，绑定整个 scrutinee 值 |

裸标识符若与 scrutinee 枚举类型的某个变体名相同，它是变体模式而非绑定——变体名优先，因此 `none` 永远不会读作绑定名。`_` 是通配符，不能作绑定名。完整路径的前缀（`Option<i32>.some(v)`）必须解析为 scrutinee 自己的枚举类型。

```penguin
enum State { on; off; broken; }
fun label(s: State) -> string {
    return match (s) {
        on | off => "powered";     // or over payload-less variants
        broken   => "broken";
    };
}

fun bucket(n: i64) -> string {
    return match (n) {
        1 | 2 | 3 => "low";        // or over literals
        4 | 5     => "high";
        _         => "other";      // wildcard closes the match
    };
}

fun greet(name: string) -> string {
    return match (name) {
        "bob"   => "hi bob";
        "alice" => "hey alice";
        other   => "who?";         // binding arm closes the match
    };
}
```

### 守卫与落入下一臂

臂可以在模式与 `=>` 之间携带守卫（guard）：`pattern if (cond) => body;`。守卫在模式命中之后求值，**可以引用本臂的载荷绑定**——这是守卫的主要用途。守卫条件必须是 `bool`。

**守卫失败时落入下一臂**继续尝试，而不是跳出整个 match：

```penguin
enum Lex { kw: string; ident: string; punct; }
fun kind(l: Lex) -> string {
    return match (l) {
        kw(s)     if (s.length() > 3) => "long-kw:" + s;
        kw(s)                      => "kw:" + s;
        ident(s)  if (s.length() > 2) => "long-ident:" + s;
        ident(s)                   => "ident:" + s;
        punct                      => "punct";
    };
}

initial {
    println(kind(new Lex.kw("let")));       // kw:let — guard failed, fell through
    println(kind(new Lex.kw("match")));     // long-kw:match
    println(kind(new Lex.ident("alpha")));  // long-ident:alpha
    println(kind(new Lex.ident("x")));      // ident:x — guard failed, fell through
    println(kind(new Lex.punct()));         // punct
}
```

### 穷尽性与可达性

各臂在编译期受检：

* **枚举 scrutinee** 的每个变体都必须被某个臂覆盖——`_` 或裸绑定臂覆盖全部。缺少变体是编译错误，错误信息会列出缺失的变体名。
* **数值、`string` 或 `char` scrutinee** 必须有无守卫的 `_` 或裸绑定臂。`bool` 是例外：`true` 与 `false` 两臂合起来即穷尽。
* **带守卫的臂不计入覆盖**——守卫可能运行期失败，编译器不依赖它。
* 检查在**语句位置**同样强制。其余情况无事可做时写 `_ => {};`。

某臂的覆盖已被之前无守卫臂完全覆盖、某臂重复了之前臂的字面量、或某臂位于恒命中臂（`_` 或裸绑定）之后，该臂**不可达**，是编译错误。守卫臂永不判不可达——守卫成败是运行期才知道的事。

### 载荷绑定

绑定载荷遵循枚举赋值语义（[枚举](./06_Enum.md) §分类）：

* **值类型载荷**（数值、`bool`、`char`、内嵌枚举）**拷贝**进绑定。`mut v` 改的是局部拷贝，scrutinee 保留原载荷。
* **引用类型载荷**（class、`string`、数组）与 scrutinee **共享同一对象**——通过绑定调用 `mut this` 方法、写 `mut` 字段，作用的是原对象。

```penguin
class Cell { impl IReferenceType; v: i64; fun new(mut this, s: i64) { this.v = s; } fun add(mut this, d: i64) { this.v = this.v + d; } }
enum Opt { some: i64; none; }
enum Hold { cell: mut Cell; empty; }
initial {
    let v : mut Opt = new Opt.some(10);
    match (v) {
        some(mut n) => { n = n + 1; println(cast<string>(n)); };  // 11
        none        => { };
    };
    println(cast<string>(v.some));   // 10 — the scrutinee kept its payload

    let c : mut Cell = new Cell(100);
    let h : Hold = new Hold.cell(c);
    match (h) {
        cell(cc) => { cc.add(5); };  // the binding shares the Cell object
        empty    => { };
    };
    println(cast<string>(c.v));      // 105
}
```

绑定只在**本臂**内可见——一个臂的守卫与臂体读不到另一个臂的绑定。不同臂绑定同名是允许的，各臂各是各的绑定。

### match 作为表达式

各臂体类型必须兼容——与 if 表达式分支同一条规则。臂体以 `return`/`break` 结尾时照常生效，该臂不参与 match 的值类型。语句位置上值被丢弃：

```penguin
enum Opt { some: i64; none; }
fun pop(v: Opt) -> i64 {
    match (v) {
        some(n) => { return n; };
        none    => { let neg : i64 = 0; return neg - 1; };
    };
    return 0;
}
```

### 限制

嵌套模式（`some(some(v))`）、类型模式、range 模式，以及带绑定或载荷的 or 成员，都不在当前模式语言里。char 字面量臂（`'{'`）报 `E_UNSUPPORTED`——改为绑定该值后用守卫判断：

```penguin
fun classify(c: char) -> string {
    return match (c) {
        t if (t == '{') => "open";
        t if (t == '}') => "close";
        t               => "other";
    };
}
```

## 模式匹配

`match` 是模式匹配的主要形式。两个轻量形式仍然好用：

* `is` 检查（`a is Option<i32>.some`，见[枚举](./06_Enum.md)）回答"是不是某个变体"这一个问题，并用变体名读取载荷（`a.some`）。只需要一两次检查时，把它与 `if`/`else` 组合：

```penguin
if (a is Option<i32>.some) {
    println("some " + cast<string>(a.some));
} else if (a is Option<i32>.none) {
    println("none");
}
```

* try-bind（`if (let v := a.some)`，见上文）是双臂 match 的语法子集：`if (let v := a.some) B else E` 与 `match (a) { some(v) => B; none => E; }` 行为相同。只需要区分"一个带载荷变体与其余全部"时优先用它。
