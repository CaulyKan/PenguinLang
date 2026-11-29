# 枚举

Penguin-lang 支持 Rust 风格的枚举：一组命名变体，每个可选携带载荷。最常用的枚举类型之一是 `Option<T>`，可为 `some` 或 `none`。

带泛型参数的枚举用 `#template` 声明（见 [Class](./05_Class.md)）：
```
#template(T: type)
enum Option {
	some: T;
	none;
}

let a : mut Option<i32> = new Option<i32>.none();
initial {
	a = new Option<i32>.some(1);
}
```

## 构造枚举值
枚举值总是用 `new` 构造，无载荷变体也带括号：
```
let a = new Option<i32>.some(1);
let b = new Option<i32>.none();
```

## 检查枚举
对枚举做分派的首选形式是 `match`——带穷尽性检查并可绑定载荷（见[基本执行流](./02_BasicExecutionFlow.md)）：
```
initial {
    let a = new Option<i32>.some(1);
    match (a) {
        some(v) => println("a is some(" + cast<string>(v) + ")");
        none    => println("a is none");
    }
}
```
只需要检查单个变体时，'is' 关键字仍然可用。用变体名读取载荷，例如 `a.some`。
```
initial {
	let a = new Option<i32>.some(1);
	if (a is Option<i32>.some) {
		println("a is some(" + cast<string>(a.some) + ")");
	} else if (a is Option<i32>.none) {
		println("a is none");
	}
}
```
比较两个枚举值是否相等时，把两者都转换为 `string`：
```
if (cast<string>(a) == cast<string>(b)) { ... }
```
`match` 只按变体分派——不比较载荷，枚举相等仍按上面的 `cast<string>` 方式处理。

## 载荷视图的可变性
通过变体名读取载荷（`e.some`）得到的是一个视图，它的可变性取决于载荷的声明方式：

*   **不写标记**（`some: Leaf;`）：视图跟随枚举值自身的视图。经 `mut` 枚举绑定读出的载荷可变；经不可变绑定读出的载荷不可变。
*   **`mut`**（`some: mut Leaf;`）：载荷恒可变，无论经哪种视图访问枚举值。
*   **`!mut`**（`some: !mut Leaf;`）：载荷恒不可变。
*   **泛型参数**（`#template` 枚举里的 `some: T;`）：视图来自类型实参——`Box<mut Leaf>` 给出可变载荷，`Box<Leaf>` 给出不可变载荷。

可变的载荷视图就是可变的接收者：可以在它上面调用 `mut this` 方法，也可以给它的字段赋值。不可变的视图这两种操作都会被拒绝。
```
class Leaf {
	v: i32 = 0;
	fun inc(mut this) { this.v = this.v + 1; }
}
enum Box {
	some: Leaf;
	none;
}
initial {
	let e : mut Box = new Box.some(new Leaf());
	e.some.inc();                      // OK：e 可变，所以 e.some 是可变视图
	e.some.v = e.some.v + 10;          // OK
	println(cast<string>(e.some.v));   // 11

	let f : Box = new Box.some(new Leaf());
	f.some.inc();                      // 编译错误：f.some 是不可变视图
}
```
视图跟随的是枚举值的类型，而不是读取它的写法。从容器里读出的元素具有容器的元素类型：`List<Box>` 的载荷不可变，`List<mut Box>` 的载荷可变。

## 枚举成员
与类一样，枚举可以有自己的成员：
```
#template(T: type)
enum Option {
	some: T;
	none;

	// 方法
	fun value_or(this, default_val: T) -> T {
		if (this.is_none()) {
			return default_val;
		} else {
			return this.some;
		}
	}

	// 但枚举不能有构造器
}
```

## 分类
枚举是**值类型**：赋值复制整个带标签联合（标签 + 载荷）。载荷字段为引用类型时仍共享被引用对象。枚举可实现接口（枚举同样支持虚表分派，见[接口](./07_Interface.md)）。
