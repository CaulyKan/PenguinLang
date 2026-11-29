# 数据类型

PenguinLang 是静态类型的。当编译器能从初始化器或上下文推断时，可省略显式类型标注。

本章定义基元类型、值/引用分类、可变性与赋值语义。类、枚举、接口有各自章节；泛型用 `#template` 声明（见 [Class](./05_Class.md) 与[元编程](./11_MetaProgramming.md)）。

## 基元类型

| 类型名 | 大小 |
| --------- | ---- |
| i8        | 1    |
| i16       | 2    |
| i32       | 4    |
| i64       | 8    |
| u8        | 1    |
| u16       | 2    |
| u32       | 4    |
| u64       | 8    |
| bool      | 1    |
| char      | 4    |
| float (f32) | 4  |
| double (f64) | 8 |
| string    | 引用 |
| void      | 0    |

`float`/`double` 是关键字拼写；`f32`/`f64` 是可用别名。

`string` 是**不可变引用类型**：字符串值是指向带头部块（`metaptr + length + data`，见 *EmperorPenguin LLVM*）的指针，创建后内容不可修改（每个产生字符串的内建操作都分配新串），赋值/传参**共享指针**（正因为内容不可变，共享是安全的）。用 `==` 比较（内容相等）；用 `StringBuilder` 构建。

### `IStringOps`——字符串方法

基元 `string` 实现了 `__builtin.IStringOps` 接口（`impl IStringOps for string`，位于 `Builtin.penguin` / `core_builtin.penguin`），因此每个常见字符串操作都是任意字符串上的方法调用：

```penguin
let s: string = "Hello, Penguin!";
println(cast<string>(s.length()));        // 15
println(s.substring(7, 7));                // "Penguin"
println(s.to_upper());                     // "HELLO, PENGUIN!"
println("  pad ".trim());                  // "pad"
println("a-b-c".replace("-", "+"));        // "a+b+c"
for (let part : string in "one,two".split(",")) { ... }
```

| 分组 | 方法 |
| ----- | ------- |
| 查询 | `length() -> i64`、`is_empty() -> bool`、`char_at(index) -> string`（越界 → `""`）、`char_code() -> i64`（首个单元，空串 −1）、`char_code_at(index) -> i64`（越界 −1） |
| 切片 | `substring(start, length)`（钳制）、`slice(start, length)`（不钳制快速路径） |
| 搜索 | `find(sub)`、`find_from(sub, start)`、`find_last(sub)`（均 `-> i64`，−1 = 未找到；`find_last` 的空 `sub` → −1）、`contains(sub)`、`starts_with(prefix)`、`ends_with(suffix)`、`count(sub)`（不重叠；空 → 0） |
| 比较 | `equals_ignore_case(other)`、`compare(other)`（字典序，负/零/正） |
| 变换 | `to_upper()`、`to_lower()`（ASCII）、`trim()`、`trim_start()`、`trim_end()`（空白 = 空格/制表/CR/LF）、`replace(from, to)`（空 `from` → 不变）、`reverse()`、`repeat(n)`（n ≤ 0 → `""`）、`pad_left(width, ch)`、`pad_right(width, ch)`（取 `ch` 首单元，空时用空格；已 ≥ width 时无操作） |
| 分割 | `split(sep) -> mut IIterator<string>`——惰性、可 for-in；按不重叠分隔符切分，尾随分隔符产出最后一个空片段（类 Python），空 `sep` 整串产出一次 |
| 转换 | `to_int() -> i64`（失败 0）、`to_double() -> double` |

所有操作按索引/单元计（原生运行时按字节单元，BabyPenguin VM 按 UTF-16 单元——ASCII 下一致），大小写/修剪表是 ASCII。方法调用直接分派。对静态已知类型的 string 使用 `s is IStringOps` 是合法的，且在编译期折叠——由基元接口注册表判定，不发射运行时检查。该规则同样适用于每个基元的 `impl I for <基元>` 接口与密封类型（值类、枚举，双向折叠）；引用类只折叠判定为真的分支（子类可能实现更多接口），接口类型变量维持运行时检查。不支持基元的接口类型装箱：未装箱基元的唯一接口类型用法是立即调用 `cast<I>(基元).m()`（重写为实现的直连调用）；其他任何位置的基元→接口 cast 都是编译错误，真多态请使用 `Box<T>`（见[接口](./07_Interface.md) § 基元接口）。

## 引用类型与值类型

Penguin-lang 同时支持引用类型与值类型。引用类型持有对象的引用，可作为引用传给其他函数。值类型持有自身数据，赋值给其他变量时被复制。

| 类型            | 谁                                                      | 管理者                     | 赋值       |
| --------------- | -------------------------------------------------------- | ------------------------------ | ---------------- |
| 值类型     | i32、f64、bool……<br /> 实现 `IValueType` 的类 | 栈或父级数据结构 | 总是复制    |
| 引用类型 | 其他任意类型（实现 `IReferenceType`），含 `string` | GC                             | 共享引用 |

> `string` 是引用类型（赋值共享指针），但**内容不可变**——见上文说明；它不出现在值类型一行。

### `IValueType` 与 `IReferenceType`

类的值/引用身份由是否实现 `IValueType` 或 `IReferenceType` 决定。二者是标记接口——没有方法。

```penguin
class ValueClass {
	x: i32;
	y: i32;
	impl IValueType;  // 显式标记为值类型
}

class RefClass {
	data: string;
	impl IReferenceType;  // 显式标记为引用类型
}
```

### 自动分类

若类**没有**显式实现 `IValueType` 或 `IReferenceType`，编译器自动判定：

- 若类的**所有**字段都是值类型（值类型的基元——除 `string` 外的全部基元、枚举、实现 `IValueType` 的类），自动实现 `IValueType`
- 否则自动实现 `IReferenceType`

```penguin
class Point {
	x: i32;
	y: i32;
	// 字段全为值类型 → 自动 IValueType（值类型）
}

class Node {
	data: i32;
	next: Node;  // 引用类型字段 → 自动 IReferenceType（引用类型）
}

class StrBox {
	s: string;  // string 是引用类型的基元 → 自动 IReferenceType
}
```

含 `string` 字段的类按引用语义分类：赋值 `StrBox` 共享对象，经一个绑定写入会经另一个绑定可见。

### `ICopy<T>`——复制机制

`ICopy<T>` 定义类**如何**复制。它与值/引用分类**相互独立**——值类型和引用类型都可以实现 `ICopy<T>`。

```penguin
#template(T: type)
interface ICopy {
	extern fun copy(this: T) -> T;
}
```

未手动实现 `ICopy<T>` 的**值类型**，编译器自动生成逐成员复制（memcpy 风格结构体复制）的 `ICopy<T>` 实现。

**引用类型**不自动生成 `ICopy<T>`。实现 `ICopy<T>` 的引用类型必须自带深复制逻辑——且必须**显式**写出 `fun copy(this) -> Self` 方法（写在类内或 impl 块中）。若类的字段（传递地）包含引用类型，却只写空的 `impl ICopy<Self>;` 而不提供 `copy`，则是**编译错误**（`E_INTERFACE_IMPL`）：没有用户提供的 `copy`，调用会静默退化为浅克隆，使原始对象与副本共享被引用的对象。所有字段均为值类型的类保持自动生成的字节复制。

### 自动生成规则汇总

| 类显式实现 | 字段全为值类型 | 编译器追加 |
|---|---|---|
| （无） | 是 | `IValueType` + `ICopy<Self>` |
| （无） | 否 | `IReferenceType` |
| `IValueType` | — | `ICopy<Self>`（若未手动提供） |
| `IValueType` + 手动 `ICopy<Self>` | — | （无） |
| `IReferenceType` | — | （无） |

### 值复制语义实践

值类型（基元、枚举、`IValueType` 类）在**每个值模型边界复制**；`mut` 只是**编译期许可**，绝不改变值的存储、布局或共享方式：

*   **绑定与赋值复制**：`let b = a;`（或 `let mut b = a;`）给 `b` 自己独立的值副本。改 `b` 永远不会经 `a` 可见——无论任一侧有无 `mut`。
    ```penguin
    let mut a = new Point(1, 2);
    let mut b = a;   // b 是 a 的副本
    b.x = 9;         // 写 b 自己的存储
    print(cast<string>(a.x)); // 1——a 未变
    ```
*   **参数复制，接收者别名**：普通 `mut` 参数（`fun f(p : mut Point)`）收到**副本**——参数上的 `mut` 只允许改局部副本。例外是方法接收者：`mut this` 方法（`fun set(mut this, ...)`）在调用者实际槽位上调用，其写入会生效（`e.a.increment()` 改变 `e` 的载荷）。
*   **提取复制，链写入寻址槽位**：提取内联成员（`let q = w.p;`、`let q = o.some;`）产生副本。经链写入（`w.p.x = 42;`、`o.some.x = 9;`、`o.some.increment();`）是*左值寻址*——不经中间副本直接写入 `w`/`o` 内部的槽位，写入生效。
*   **非左值链写入被拒绝**：若写链的基是临时对象（`makeWrap().p.x = 9;`、`list.at(0).x = 9;`、`cast<IFoo>(x).v = 9;`），编译器报 `error[E_MUTABILITY]`——写入会落进被丢弃的副本。
*   **容器元素复制**：`List<T>` 的元素访问（`at()`、for 循环变量）复制值类型元素（值类型下 `List<mut T>` 与 `List<T>` 元素布局相同）。要让修改生效，用 `set()` 显式写回。
    ```penguin
    let x : mut Foo = a.at(i).some;
    x.setVal(x.getVal() + 10);
    a.set(i, x);     // 不写回，修改留在副本里
    ```
*   **值类型转接口装箱（复制）**：`let i : IMyInterface = cast<IMyInterface>(p);` 把 `p` 复制进新的箱；之后对 `p` 的修改经 `i` 不可见。绑定与调用参数处的隐式值→接口转换同理。
*   **递归值布局是错误**：内联字段图包含自身的值类/枚举没有有限布局；编译器报 `error[E_SIZE_CYCLE]`。刻意的间接请用引用类型或 `Box<T>`。

## 可变性

Penguin-lang 有一套编译期强制、显式而细粒度的可变性系统，目标是防止意外修改、促成更可预测的代码。

### 变量声明与可变性关键字
变量用 `let` 声明，共四种形式：

*   **`let x : T = v`**：不可变绑定，不可变值。
    ```penguin
    let x : i32 = 10; // x 不可变
    x = 20;          // 编译错误：不能重赋值不可变变量
    ```
*   **`let x : mut T = v`**：不可变绑定，可变值——`mut` 在**类型**上。
    ```penguin
    let y : mut i32 = 20; // y 可变
    y = 30;              // OK：可以重赋值可变变量
    ```
*   **`let mut x = v`**：可变绑定，类型推断——`mut` 在 `let` 上，且**不允许**类型标注。
    ```penguin
    let mut z = 30; // z 可变，推断为 i32
    z = 40;        // OK
    let mut z : i32 = 30; // 编译错误：'let mut' 不能与显式类型标注同用
    ```
*   **`let x : !mut T = v`**：显式标记值不可变。
    ```penguin
    let w : !mut i32 = 30; // w 显式不可变
    w = 40;               // 编译错误
    ```

### 整数字面量的默认类型与类型推断

**不带类型标注的整数字面量是 `i32`**。放不进 `i32` 的字面量按**值**依次退回
`i64`、`u64`；三者都放不下的字面量是编译错误（绝不会被悄悄变成浮点数）。

```penguin
let a = 5;                        // a : i32
let mut c = 1;                    // c : i32——所以 `c = 300;` 合法
let big = 7000000000;             // big : i64（放不进 i32）
let huge = 18446744073709551615;  // huge : u64（放不进 i64）
```

这条规则的推论：

*   **带标注的槽位按值接收放得下的字面量**。字面量自己的 i32 默认类型不会挡住它：
    `let x : u8 = 5;` 与 `let y : i64 = 5;` 都合法，常量按声明类型存储。放不下的字面量
    被拒绝（`let x : u8 = 300;`、`let x : i32 = 7000000000;`）。
*   **取负的字面量按含负号的值判断**：`let x : i8 = -5;` 合法，`let x : u64 = -1;` 不合法。
*   **混合宽度的算术与比较按较宽的类型统一**，前提是拓宽方向的转换（i32 → i64 / u64 /
    f32 / f64）。推断成 `i : i32` 的 `while (i < a.size())` 与 `u64` 长度仍然可用。
*   **浮点字面量仍是 `f64`**，**字符字面量仍是 `char`**。

### 类成员可变性
类成员也可用 `mut` 或 `!mut` 声明。

*   **默认（隐式不可变）**：成员未写 `mut`/`!mut` 时，可变性跟随所属对象。
    ```penguin
    class MyClass {
        a : i32 = 1; // 'a' 隐式不可变
    }
    let obj : MyClass = new MyClass();
    obj.a = 2; // 编译错误：不能赋值不可变成员
    let obj2 : mut MyClass = new MyClass();
    obj2.a = 2; // OK
    ```
*   **显式可变成员**：
    ```penguin
    class MyClass {
        b : mut i32 = 1; // 'b' 显式可变
    }
    let obj : MyClass = new MyClass();
    obj.b = 2; // OK：'b' 可变，即使 'obj' 不可变
    ```
*   **显式不可变成员**：
    ```penguin
    class MyClass {
        c : !mut i32 = 1; // 'c' 显式不可变
    }
    let obj : mut MyClass = new MyClass();
    obj.c = 2; // 编译错误：不能赋值显式不可变成员
    ```

### 可变性与泛型
可变性可用于泛型类型参数与成员。

*   **泛型成员可变性**：
    ```penguin
    #template(T: type)
    class Box {
        value : T; // 'value' 的可变性继承自 'T'
    }
    initial {
        let b : Box<mut i32> = new Box<mut i32>(1); // 'b' 内的 'value' 可变
        b.value = 2; // OK
    }
    ```
*   **泛型成员的显式可变性**：
    ```penguin
    #template(T: type)
    class Container {
        data : mut T; // 'data' 永远可变，无论 'T'
        data2 : !mut T; // 'data2' 永远不可变，无论 'T'
    }
    initial {
        let c : Container<i32> = new Container<i32>(1);
        c.data = 2; // OK
    }
    ```
*   **类型实参的可变性是类型的一部分**：`C<mut T>` 与 `C<T>` 是不同类型——类型实参的可变性参与特化身份与赋值兼容。丢弃可变性（`C<mut T>` → `C<T>`）允许；获得可变性（`C<T>` → `C<mut T>`）在实参是引用类型时拒绝、值类型时豁免，因为副本碰不到共享对象。这里的“值类型”按深层规则判定：基元（含 `string` 与 `char`，不含函数类型）算；枚举当且仅当每个载荷类型都算；类当且仅当被分类为值类且每个字段类型都算；成环按“不是”处理。变量、字段或返回值顶层的可变性不进身份。`array<T>` 按同一规则处理，元素就是它唯一的类型实参：`array<mut T>` 与 `array<T>` 是不同类型（见下文*原生数组*）。

### 赋值兼容性
可变性以两种相互独立的方式影响赋值：**绑定**能否重新赋值，以及不可变的**值**能否存进 `mut` 引用槽位。

*   **值类型**：赋值总是复制，可变性不影响赋值兼容。
    ```penguin
    let a : i32 = 1;
    let b : mut i32;
    b = a; // OK：'a' 的值复制给 'b'
    ```
*   **引用类型**：
    *   **给不可变绑定重新赋值**：不允许，与值的可变性无关。`let b : MyClass` 是不可变绑定，声明后不能再赋值；需要重新赋值就声明成 `let mut b`。
        ```penguin
        let a : mut MyClass = new MyClass();
        let b : MyClass;
        b = a; // 编译错误：'b' 是不可变绑定
        ```
    *   **可变值存进不可变槽位**：始终允许——丢弃可变性是安全的视图收窄。
        ```penguin
        let a : mut MyClass = new MyClass();
        let b : MyClass = a; // OK：可变视图按不可变视图存储
        ```
    *   **不可变到可变**：把显式不可变的引用存进 `mut` 引用槽位，等于把它“升级”成可变视图，之后就可能修改调用方本来按不可变持有的对象。语言规则拒绝这种存储；**深层值类型**豁免，因为它是副本（深层规则见下文《类型兼容性》）。
        ```penguin
        let a : MyClass = new MyClass();
        let b : mut MyClass = a; // 错误：不可变引用存进 mut 槽位
        b = a;                   // 错误：同一条规则
        ```

*   **执行状态（已执行）**：上面这条 `mut` 槽位规则现在在**所有**存储位置统一执行：带类型标注的 `let` 初始化、赋值语句、字段与全局初始值、类字段默认值、`match` 绑定、`return` 值（包括代码块的尾表达式），以及所有调用边界的实参槽位（普通参数、函数值参数、构造器参数、枚举载荷）。视图显式不可变的值——不可变绑定、通过不可变基座读取的成员、声明类型不是 `mut` 的调用/`return` 结果——存进 `mut T` 槽位会被拒绝；**深层值类型**豁免（副本碰不到共享对象）。BabyPenguin 与 EmperorPenguin 执行同一规则。确实需要可变视图时，应当在声明里表达——`mut` 绑定、声明为 `mut` 的字段或载荷、或返回 `mut T` 的生产者；显式 `cast<mut T>` 只是最后手段，不是常规修法。`array<mut T>.set` 与 `create_array<mut T>` 的值槽遵循同一规则（见《原生数组》）。
*   **推断的可变绑定**：`let mut x = f();` 会按绑定推断出可变槽位（`mut T`），所以生产者声明返回不可变的 `T` 时，与带标注的 `let x : mut T = f();` 一样被拒绝。只需要不可变视图时写 `let x = f();`，或者让生产者返回 `mut T`。

#### 类型兼容性

值存进带类型的槽位时——带类型标注的 `let`、赋值语句、字段写入、全局变量与类字段的初始值、函数实参、`return`——值的类型必须与槽位的类型相同，或可**隐式转换**为它：

*   **数值拓宽**：较窄的整数转较宽的整数（`i32` → `i64`），整数转浮点，整数与 `bool` 转 `string`。
*   **类到接口**：类可以隐式转换到它实现的接口。
*   **整数不收窄**：把 `i64` 变量的值赋给 `i32` 是编译错误，需要显式 `cast`。
*   **整数字面量按值判断**：字面量的值必须放得进目的整数类型的范围（`let x : i8 = 200;` 是编译错误）；放得进的字面量取目的类型的类型，尽管它不带标注时的默认类型是 `i32`（见《整数字面量的默认类型与类型推断》）。
*   **浮点与字符字面量**：浮点字面量只能初始化 `float` / `double`；字符字面量只能初始化 `char`。
*   **类型实参**：类型实参的可变性参与兼容性——`C<mut T>` 与 `C<T>` 是不同类型。丢弃可变性允许；获得可变性在实参是引用类型时拒绝、值类型时豁免（按深层规则判定：枚举看全部载荷、值类看全部字段）。

### 函数调用可变性
函数参数可指明期望的可变性。

*   **参数可变性**：
    ```penguin
    fun foo(a : MyClass, b : mut MyClass) {
        // 'a' 在 foo 内不可变，'b' 可变
    }
    initial {
        let x : MyClass = new MyClass();
        let y : mut MyClass = new MyClass();
        foo(x, y); // OK
        foo(y, x); // 编译错误：不能把不可变 'x' 传给可变参数 'b'
    }
    ```
*   **每个调用边界上的实参可变性**：上面的赋值规则适用于每一次调用的每一个实参——直接调用、方法调用的显式实参、函数值调用、构造器实参，以及 `async` 派生调用的实参。类型为**显式不可变**的实参不能传给声明为 `mut` 的形参；丢弃可变性（`mut` 实参 → 非 `mut` 形参）始终允许，形参没有 `mut` 则不施加任何约束。唯一的豁免与赋值、类型实参一致：**深层值类型**的实参是副本，被调方的写入不可能到达共享对象（`fun bump(n : mut i32)` 接受不可变的 `i32`）。「值类型」按深层规则判定——基元类型（含 `string` 与 `char`，不含函数类型）；每个载荷类型都是值类型的枚举；每个字段类型都是值类型的值类。可变性**未指定**（auto）的实参不会被拒绝。把不可变引用实参传给 `mut` 形参是 `error[E_MUTABILITY]`。

*   **方法中的 `this` 可变性**：方法可指明其调用实例的可变性。
    *   `fun myMethod(this)`：可在不可变或可变实例上调用，不能修改实例。
    *   `fun myMutableMethod(mut this)`：只能在可变实例上调用，允许修改实例。
    注意与普通参数的不对称：`mut` **参数**收到调用者值的副本（被调方内的修改不会外泄），而 `mut this` **接收者**在调用者实际对象上调用——其写入对调用者可见。
    ```penguin
    class Example {
        value : i32 = 0;
        fun get_value(this) {
            print(cast<string>(this.value));
        }
        fun set_value(mut this, new_value : i32) {
            this.value = new_value;
        }
    }
    initial {
        let immutable_ex : Example = new Example();
        immutable_ex.get_value(); // OK
        immutable_ex.set_value(1); // 编译错误：不能在不可变实例上调用可变方法

        let mutable_ex : mut Example = new Example();
        mutable_ex.get_value(); // OK
        mutable_ex.set_value(1); // OK
    }
    ```

## 原生数组 `array<T>`

`array<T>` 是单一元素类型的密集原生数组——引用类型，一等 GC 对象（精确追踪；
见 [EmperorPenguin GC](../impl-notes/29_EmperorPenguinGC.md)）。长度在创建时
固定；数组可嵌套（`array<array<i32>>` 是 `array<i32>` 引用的数组）。裸 `array<T>` 默认
**不可变**（与其他类型一致）；可写操作需要可变的数组视图，即 `mut array<T>`。

`array` 是保留的类型构造器名：用户类不能遮蔽它，不带元素类型实参的裸 `array`
在类型解析处被拒绝（`array<T> requires an element type argument`）。不存在后缀
拼写——`mut i32[]` 无法通过解析。

数组类型上的可变性有**两条互相独立的轴**：

* `array<...>` 自身的前缀（`mut array<T>`）是**容器视图**，只决定结构性写入
  （`set`、`fill`）——被替换的是数组引用本身。
* **元素类型**可以自带标记：`array<mut T>` 是合法类型，其元素**读视图**可变。
  在 `array<mut T>` 上 `a.at(i)` 返回 `Option<mut T>`——存进去的引用元素的
  可变视图（值类型元素仍然是拷贝）——`iter`/`iter_mut` 产出的迭代器元素类型
  也是 `mut T`。`array<T>` 与 `array<!mut T>` 是同一种类型，即不可变的元素
  视图（`!mut` 是默认写法的显式拼写，显示时仍写作 `array<T>`）。
  `iter_mut()` 由**这条轴**决定（与容器无关）：元素视图可变（`array<mut T>`）
  时才可调用；`array<T>` 上无论数组绑定可不可变都拒绝。迭代器只读取数组，
  所以通过不可变的数组绑定调用 `iter_mut()` 也是合法的。

因此 `array<T>` 与 `array<mut T>` 是**两种不同类型**。两者之间的赋值按泛型类型
实参规则处理（[可变性与泛型](#可变性与泛型)）：元素是**深层值类型**时允许获得
可变视图（`array<i64>` → `array<mut i64>`，反正 `at` 读出来都是拷贝）；元素是
引用类型时拒绝（`array<RFoo>` → `array<mut RFoo>`）。容器可变性与元素可变性
互不影响：`let a : array<mut i64>` 是「元素视图可变、容器不可变」，`a.set(...)`
仍会被拒绝——写入者需要 `mut array<mut i64>`。把**不可变**的 `T` 放进
`array<mut T>`（`set(i, v)`、`create_array<mut T>(len, v)` 的取值参数）和其它
调用边界实参一样遵循 immut→mut 规则：引用类型的 `T` 拒绝（否则数组会暴露一个
源处只读值的可写视图），深层值类型的 `T` 豁免（副本）。

暂无索引语法与数组字面量——元素访问走魔法方法。读操作（`at`/`size`/`iter`/`iter_mut`）
经不可变数组视图即可用（可变视图当然也可用——mut 到 immut 的传参方向合法）；
`iter_mut` 额外要求可变的**元素**视图（见上面两条轴）。结构性写操作（`set`、`fill`）
要求**可变的数组视图**，在不可变视图上调用会被编译期拒绝。判断依据是视图的类型，
与接收者怎么写无关：绑定、字段、从另一个数组里读出的元素、调用结果，都按同一种
方式判定。

* `a.at(i) -> Option<T>`——读第 `i` 个元素；越界返回 `none`
* `a.set(i, v)`——写第 `i` 个元素；越界为无操作（需要可变的数组视图）
* `a.size() -> u64`——元素个数
* `a.iter()` / `a.iter_mut()`——迭代（`for (let x in a) ...`）；`iter_mut` 需要 `array<mut T>`

```penguin
initial {
    let a : mut array<i32> = create_array(5, 0);       // 5 个 0
    a.set(0, 10);
    let first : i32 = a.at(0).some;               // 10（at 返回 Option）
    let total : mut i64 = 0;
    for (let v in a) { total += v; }              // 迭代

    let row : mut array<i32> = create_array(2, 7);
    let grid : mut array<array<i32>> = create_array(2, row);
    row.set(1, 9);                    // OK：row 是可变的数组视图
    grid.at(0).some.set(1, 42);       // 编译错误：grid.at(0).some 是从 grid 里读
                                       // 出来的，类型是 grid 的元素类型 array<i32>
                                       // ——不可变视图

    let b : mut array<i64> = create_array_with(4, fun (i: u64) -> i64 {
        return cast<i64>(i) * cast<i64>(i);       // 0, 1, 4, 9
    });
}
```

构造：`create_array<T>(len, fill)` 把每个槽位填为 `fill`（对引用元素意味
着每个槽持有**同一个**引用）；`create_array_with<T>(len, f)` 用 `f(i)` 初始
化第 `i` 槽。不存在空引用数组——创建必须给初始值。

值类（ICopy）元素是整结构拷贝语义：读元素是把整个 struct 从槽位拷出，
写元素是整个 struct 拷入。值类元素上 `let x = a.at(i).some;` 拥有独立副本。

## 内建数据结构

Penguin-lang 提供若干内建数据结构。

*   **`Option<T>`**：可选值。可以是 `some(T)` 或 `none`。用于替代 `null` 安全表达值缺失。
    ```penguin
    #template(T: type)
    enum Option {
        some: T;
        none;
    }
    ```
*   **`Result<T, E>`**：用于返回与传播错误。可以是 `ok(T)` 或 `error(E)`。
*   **`List<T>`**：可增长的堆上列表。元素访问（`at()`、for 循环变量）**复制**值类型元素——用 `set()` 写回修改（见*值复制语义实践*）。
*   **`Queue<T>`**：队列。

### 迭代与元素可变性

迭代器接口回答两个互相独立的问题：

* **`iter()` 是只读路径**，任何容器绑定上都能调用（它只创建游标，从不修改容器）。
* **只有迭代器的「元素类型」可变时才能调用 `iter_mut()`**——`List<mut RFoo>`、
  `array<mut RFoo>`、`std.HashMap<K, mut V>`，或产出 `mut T` 的迭代器。容器绑定
  自身可不可变与此无关：`let l : List<mut RFoo> = ...; l.iter_mut()` 合法，而
  可变的 `List<RFoo>` 绑定没有可调用的 `iter_mut()`。判定依据是 `iter_mut()`
  返回类型里的**最后一个类型实参**（`_ListIterator<mut RFoo>`、
  `KeyValuePairIterator<K, mut V>`），不是接收者的类型实参。
* **for-in 循环永远脱糖为 `iter()`。** 要可变迭代必须显式写出：
  `for (let x : mut RFoo in l.iter_mut())`。可变循环变量
  （`let x : mut T` / `let mut x`）在元素是可变视图或值类型（此时变量是可变
  副本）时合法，在元素是不可变引用类型时是编译错误。
* `std.HashMap` 的 `KeyValuePair` 的 `key` 只读，`value` 跟随映射的值类型实参：
  在 `HashMap<K, mut V>` 的 pair 上 `p.value` 可写，而 `p.key = ...` 一律拒绝。
* 调度器的 `MultiInput` 把注册的信号源存成可变元素视图（`mut ISource<T>`），
  因此经 `iter()`/`iter_mut()` 迭代它们不需要内部强制转换。

## `Self` 类型
`Self` 关键字可在类或接口内指代当前类或接口的类型。

```penguin
interface IFoo {
    fun a() -> Self;
}

class Foo {
    fun a() -> Self {
        return new Foo();
    }
}
```

## 类型别名
`type` 关键字为已有类型创建新名字。

```penguin
type MyInt = i32;

let x : MyInt = 10;
```

## 类型检查与转换
Penguin-lang 用 `cast` 函数做类型转换，`is` 关键字做类型检查。

```
let a : i32 = 1;
let b : f32 = cast<f32>(a);

if (a is i32) {
    // ...
}
```

隐式类型转换规则：
 * 安全的基元类型转换，包括 i32 到 i64、f32 到 f64 等。
 * 基元类型到 string 的转换。
 * 对象到其实现接口的转换。

```
let a : i32 = 1;
let b : i64 = 2;

b = a; // OK
a = b; // 编译错误
a = cast<i32>(b); // OK，但可能损失数据
```

类/接口类型之间的转换：对象 → 已实现接口是隐式的；接口 → 具体类需要 `cast`（接口下转失败抛运行时错误）；值类型 → 接口装箱（复制），接口 → 值类型拆箱。
