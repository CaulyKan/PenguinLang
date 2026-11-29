# Enum

Penguin-lang supports Rust-style enums: a set of named variants, each optionally carrying a payload. One of the most commonly used enum types is `Option<T>`, which can be `some` or `none`.

Enums with generic parameters are declared with `#template` (see [Class](./05_Class.md)):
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

## Constructing an enum value
Enum values are always constructed with `new`, with parentheses even for variants without a payload:
```
let a = new Option<i32>.some(1);
let b = new Option<i32>.none();
```

## Checking an enum
The primary way to dispatch on an enum is `match` — exhaustive checking with payload bindings (see [Basic Execution Flow](./02_BasicExecutionFlow.md)):
```
initial {
    let a = new Option<i32>.some(1);
    match (a) {
        some(v) => println("a is some(" + cast<string>(v) + ")");
        none    => println("a is none");
    }
}
```
For a single variant check the 'is' keyword still works. Use the variant name to read the payload, e.g. `a.some`.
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
To compare two enum values for equality, cast both to `string`:
```
if (cast<string>(a) == cast<string>(b)) { ... }
```
`match` dispatches on the variant only — it does not compare payloads, so enum equality still goes through `cast<string>` as above.

## Payload view mutability
Reading a payload through the variant name (`e.some`) yields a view whose mutability follows the payload's declaration:

*   **No marker** (`some: Leaf;`): the view follows the enum value's own view. Through a `mut` enum binding the payload is mutable; through an immutable one it is immutable.
*   **`mut`** (`some: mut Leaf;`): the payload is always mutable, whatever view the enum value is reached through.
*   **`!mut`** (`some: !mut Leaf;`): the payload is never mutable.
*   **A generic parameter** (`some: T;` in a `#template` enum): the view comes from the type argument — `Box<mut Leaf>` hands out mutable payloads, `Box<Leaf>` immutable ones.

A mutable payload view is a mutable receiver: `mut this` methods can be called on it and its fields can be assigned. An immutable view is rejected for both.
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
	e.some.inc();                      // OK: e is mutable, so e.some is a mutable view
	e.some.v = e.some.v + 10;          // OK
	println(cast<string>(e.some.v));   // 11

	let f : Box = new Box.some(new Leaf());
	f.some.inc();                      // Compile-time ERROR: f.some is an immutable view
}
```
The view follows the enum value's type, not the spelling it is read through. An element read out of a container has the container's element type: with `List<Box>` the payload is immutable, with `List<mut Box>` it is mutable.

## Enum members
Like classes, enums can have their own members:
```
#template(T: type)
enum Option {
	some: T;
	none;

	// method
	fun value_or(this, default_val: T) -> T {
		if (this.is_none()) {
			return default_val;
		} else {
			return this.some;
		}
	}

	// however, enums can't have a constructor
}
```

## Classification
Enums are **value types**: assignment copies the whole tagged union (tag + payload). A payload field of a reference type still shares the referenced object. Enums may implement interfaces (vtable dispatch works for enums as well, see [Interface](./07_Interface.md)).
