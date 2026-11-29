# Basic Execution Flow

This chapter defines PenguinLang's control flow: `if`, `while`, `for`, `match`, `try`/`catch`, and the related expression forms. Coroutines (`wait`, `async`) are part of the execution flow too but are defined in [Async & Timing Model](./09_AsyncAndTimingModel.md).

`if`, `while`, and code blocks are **expressions as well as statements** — a block's value is its last expression.

## if / else

`if` works as a statement and as an expression. In expression position the value is the last expression of the executed branch:

```penguin
if (x > 0) { print("positive"); }
else if (x == 0) { print("zero"); }
else { print("negative"); }

let y : i32 = if (x == 1) { 2 } else { 3 };
```

The condition must be `bool`. The branches of an if-expression must have compatible types.

## while

`while` also works as an expression; its value comes from `break <expr>;`:

```penguin
while (i < 10) { i += 1; }

let found : i64 = while (true) {
    if (at_end()) { break -1; }
    step();
};
```

The binding that receives a while-expression value needs an explicit type annotation (`let mut z = while ...` without one is rejected). A `break` without a value yields `void`. A while-expression whose loop never breaks evaluates to `void`.

## for

`for` is for-in only — there is no C-style `for(;;)`. The loop variable may carry a type annotation. A for loop ALWAYS desugars to `iter()` (the read-only path); it never calls `iter_mut()` implicitly. To iterate mutably, write the iterator yourself: `for (let x : mut T in c.iter_mut())`.

```penguin
for (let i : i64 in range(0, 3)) {
    print(cast<string>(i));      // 012
}

for (let item in list) { ... }                      // uses iter()
for (let x : mut Foo in list.iter_mut()) { ... }    // explicit mutable iterator
```

The iterable desugars to `iter()` over `IIterator<T>.next() -> Option<T>`; an expression that is already an iterator is used as-is. `let mut` cannot be combined with an explicit type — `for (let mut i : i64 in ...)` is a compile error.

A MUTABLE loop variable (`let x : mut T` / `let mut x`) is checked against the iteration's ELEMENT type: it is legal when the element is a mutable view (`List<mut Foo>`, `array<mut Foo>`, an iterator yielding `mut Foo`) or a VALUE type (primitive, enum, value class — the variable is then a mutable copy); over an immutable REFERENCE-type element it is a compile error telling you to use a container of `mut T` or call `iter_mut()` explicitly. `iter_mut()` itself is callable only when its iterator's element type is mutable, regardless of whether the container binding is mutable.

`range(start, end)` produces the standard integer iterator (end-exclusive). Iterator combinators (`map`/`filter`/`reduce`/`all`/`any`/`into`) are available on the concrete iterator classes on the native compilers — see [Function](./04_Function.md).

## break / continue / return

* `break;` / `break <expr>;` exits the enclosing loop (with a value for while-expressions).
* `continue;` jumps to the next loop iteration.
* `return;` / `return <expr>;` exits the current function. A non-void function must return on all paths (checked by the compiler); a function whose body ends in an expression returns it implicitly.
* Inside an `initial` block, `return` ends that routine.

`break`/`continue` outside a loop and `return` value/type mismatches are compile errors.

## Block Expressions

A `{ ... }` block is an expression whose value is its final expression:

```penguin
fun foo() -> i32 {
    let x = { 1 };
    let y = if (x == 1) { 2 } else { 3 };
    let z = while (true) { break 4; };
    return x + y + z;             // 1 + 2 + 4
}
```

## try-bind

`if (let x := expr)` binds the payload of an optional value and runs the body only when it is readable:

```penguin
initial {
    let a = new Option<i32>.some(42);
    if (let v := a.some) {
        print(cast<string>(v));   // runs only when a holds a payload
    } else {
        print("none");
    }
}
```

An optional type annotation is allowed: `if (let v : i32 := a.some)`. The `else` branch runs when the value is not readable (the `none` case). The bound expression may read a global `Option` as well as a local — a module-level `let a = new Option<i32>.some(42);` followed by `if (let v := a.some)` prints the payload the same way.

## try / catch

`panic(msg)` throws a `RuntimeError`; `try`/`catch` catches it:

```penguin
try {
    panic("boom");
} catch (e) {
    print(e.message);             // RuntimeError has .message and .code
}
```

The catch variable `e` is a `__builtin.RuntimeError` value with `message: string` and `code: i64` fields. Uncaught panics terminate the program with a nonzero exit code. Runtime errors raised by the runtime itself (channel closed, etc.) are caught by the same mechanism.

## match

`match` is a dispatch over an enum or a primitive value with exhaustiveness checking (the compiler verifies that the arms cover every possible value). It works as a statement and as an expression, like `if`:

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

The general shape is `match (scrutinee) { pattern [if (guard)] => body; ... }` — one or more arms (arm = one `pattern => body` line), each closed by `;`. The scrutinee (the matched expression) must be of an enum type, or a numeric, `bool`, `string` or `char` type; a class or interface scrutinee is a compile error.

**The scrutinee is evaluated exactly once** — the compiler stores it in a hidden immutable temp that every arm condition and guard reads. Side effects in the scrutinee happen once, and writes to the scrutinee's origin (a field, a local) inside an arm body do not change what the arms match on.

In expression position the match's value is the body of the executed arm; in statement position the value is discarded, and arms whose bodies are `void` blocks are the usual shape.

### Pattern kinds

| Pattern | Form | Meaning |
|---|---|---|
| literal | `1`, `"abc"`, `true` | compares the scrutinee with `==` (numeric, `bool`, `string` scrutinees) |
| variant, no payload | `none`, `JsonValue.json_null` | same as an `is` check; the short name and the full path are equivalent spellings |
| variant, payload | `some(v)`, `some(mut v)`, `some(_)` | matches the variant and binds its payload to `v`; `_` discards the payload; `mut v` is a mutable binding |
| or | `on \| off`, `1 \| 2 \| 3` | matches when any member matches — all members are payload-less variants, or all are literals |
| wildcard | `_` | always matches, binds nothing |
| binding | `t`, `mut t` | always matches, binds the whole scrutinee value |

A bare name that spells a variant of the scrutinee's enum type is a variant pattern, not a binding — variant names take priority, so `none` is never read as a binding name. `_` is the wildcard and cannot be used as a binding name. The prefix of a full path (`Option<i32>.some(v)`) must resolve to the scrutinee's own enum type.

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

### Guards and fallthrough

An arm may carry a guard between the pattern and `=>`: `pattern if (cond) => body;`. The guard is evaluated after the pattern has matched and **may reference the arm's own payload bindings** — that is the main use of guards. The guard condition must be `bool`.

**A failing guard falls through to the next arm**, not out of the match:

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

### Exhaustiveness and reachability

The arms are checked at compile time:

* An **enum scrutinee** must have every variant covered by some arm — a `_` or binding arm covers everything. A missing variant is a compile error that names the missing variants.
* A **numeric, `string` or `char` scrutinee** must have an unguarded `_` or binding arm. `bool` is the exception: `true` and `false` arms together are exhaustive.
* **A guarded arm never counts as coverage** — its guard may fail at runtime, so the compiler does not rely on it.
* The check applies in **statement position** too. When there is nothing to do for the remaining cases, write `_ => {};`.

An arm is **unreachable** (a compile error) when its cases are already fully covered by earlier unguarded arms, when it duplicates a literal of an earlier arm, or when it follows an always-matching arm (`_` or a binding). Guarded arms are never reported unreachable — whether their guard succeeds is a runtime fact.

### Payload bindings

Binding a payload follows the enum assignment semantics ([Enum](./06_Enum.md) §Classification):

* A **value-type payload** (numeric, `bool`, `char`, nested enum) is **copied** into the binding. `mut v` rebinds the local copy; the scrutinee keeps its original payload.
* A **reference-type payload** (class, `string`, array) **shares the object** with the scrutinee — `mut this` calls and `mut` field writes through the binding act on the original object.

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

Bindings are visible only inside their own arm — the guard and body of one arm cannot read another arm's binding. Binding the same name in different arms is allowed; each arm gets its own binding.

### match as an expression

The arm bodies must have compatible types — the same rule as if-expression branches. An arm body that ends in `return`/`break` exits as usual and does not participate in the type of the match. In statement position the value is discarded:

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

### Restrictions

Nested patterns (`some(some(v))`), type patterns, range patterns, and or-pattern members that bind or carry payloads are not part of the pattern language. A char literal arm (`'{'`) is rejected with `E_UNSUPPORTED` — bind the value and test it in the guard instead:

```penguin
fun classify(c: char) -> string {
    return match (c) {
        t if (t == '{') => "open";
        t if (t == '}') => "close";
        t               => "other";
    };
}
```

## Pattern Matching

`match` is the primary form of pattern matching. Two lighter forms remain useful:

* An `is` check (`a is Option<i32>.some`, see [Enum](./06_Enum.md)) answers a single variant question and reads the payload by name (`a.some`). Combine it with `if`/`else` when one or two checks are all you need:

```penguin
if (a is Option<i32>.some) {
    println("some " + cast<string>(a.some));
} else if (a is Option<i32>.none) {
    println("none");
}
```

* try-bind (`if (let v := a.some)`, see above) is the syntax subset of a two-arm match: `if (let v := a.some) B else E` behaves the same as `match (a) { some(v) => B; none => E; }`. Prefer it when the only distinction is one payload-carrying variant versus everything else.
