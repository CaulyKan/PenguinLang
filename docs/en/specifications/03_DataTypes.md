# Data Types

PenguinLang is statically typed. Explicit type annotations may be omitted when the compiler can infer the type from an initializer or context.

This chapter defines the primitive types, the value/reference classification, mutability, and assignment semantics. Classes, enums, and interfaces have their own chapters; generics are declared with `#template` (see [Class](./05_Class.md) and [Meta Programming](./11_MetaProgramming.md)).

## Primitive Types

| type name | size |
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
| string    | reference |
| void      | 0    |

`float`/`double` are the keyword spellings; `f32`/`f64` are accepted aliases.

`string` is an **immutable reference type**: a string value is a pointer to a header-prefixed block (`metaptr + length + data`, see *EmperorPenguin LLVM*), contents can never be modified after creation (every builtin producing a string allocates a fresh one), and assignment/argument passing **shares the pointer** (safe precisely because contents are immutable). Compare with `==` (content equality); build with `StringBuilder`.

### `IStringOps` — string methods

The primitive `string` implements the `__builtin.IStringOps` interface (`impl IStringOps for string`, in `Builtin.penguin` / `core_builtin.penguin`), so every common string operation is available as a method call on any string:

```penguin
let s: string = "Hello, Penguin!";
println(cast<string>(s.length()));        // 15
println(s.substring(7, 7));                // "Penguin"
println(s.to_upper());                     // "HELLO, PENGUIN!"
println("  pad ".trim());                  // "pad"
println("a-b-c".replace("-", "+"));        // "a+b+c"
for (let part : string in "one,two".split(",")) { ... }
```

| Group | Methods |
| ----- | ------- |
| Query | `length() -> i64`, `is_empty() -> bool`, `char_at(index) -> string` (OOB → `""`), `char_code() -> i64` (first unit, −1 if empty), `char_code_at(index) -> i64` (−1 if OOB) |
| Slicing | `substring(start, length)` (clamped), `slice(start, length)` (unclamped fast path) |
| Search | `find(sub)`, `find_from(sub, start)`, `find_last(sub)` (all `-> i64`, −1 = not found; empty `sub` in `find_last` → −1), `contains(sub)`, `starts_with(prefix)`, `ends_with(suffix)`, `count(sub)` (non-overlapping; empty → 0) |
| Compare | `equals_ignore_case(other)`, `compare(other)` (lexicographic, negative/zero/positive) |
| Transform | `to_upper()`, `to_lower()` (ASCII), `trim()`, `trim_start()`, `trim_end()` (whitespace = space/tab/CR/LF), `replace(from, to)` (empty `from` → unchanged), `reverse()`, `repeat(n)` (n ≤ 0 → `""`), `pad_left(width, ch)`, `pad_right(width, ch)` (first unit of `ch`, space when empty; no-op when already ≥ width) |
| Split | `split(sep) -> mut IIterator<string>` — lazy, for-in ready; pieces between non-overlapping separators, a trailing separator yields one final empty piece (Python-like), empty `sep` yields the whole string once |
| Convert | `to_int() -> i64` (0 on failure), `to_double() -> double` |

All operations are index/unit-based (byte units on the native runtime, UTF-16 units on the BabyPenguin VM — identical for ASCII) and the case/trim tables are ASCII. Method calls dispatch directly. `s is IStringOps` on a statically-known string is legal and folds at compile time — the primitive interface registry answers it and no runtime check is emitted. The same holds for every primitive's `impl I for <prim>` interfaces and for sealed types (value classes, enums, both directions); reference classes fold only a positive answer (a subclass may implement more interfaces), and interface-typed variables keep the runtime check. Interface-typed boxing of primitives is not supported: the only legal interface-typed use of an unboxed primitive is the immediate call `cast<I>(prim).m()` (rewritten to the impl's direct call); any other primitive-to-interface cast is a compile error, and true polymorphism goes through `Box<T>` (see [Interfaces](./07_Interface.md) § Primitive Interfaces).

## Reference Types and Value Types

Penguin-lang supports both reference types and value types. A reference type is a type that holds a reference to an object, and can be passed to other functions as reference. A value type is a type that holds its own data, and can be copied when assigned to another variable.

| Type            | Who                                                      | Managed By                     | Assignment       |
| --------------- | -------------------------------------------------------- | ------------------------------ | ---------------- |
| Value types     | i32, f64, bool...<br /> classes that implement `IValueType` | Stack or Parent Data Structure | Always copied    |
| Reference types | any other types (implements `IReferenceType`), incl. `string` | GC                             | Shared reference |

> `string` is a reference type (shared pointer on assignment), but with **immutable contents** — see the note above; it never appears in the value-type row.

### `IValueType` and `IReferenceType`

A class's value/reference type status is determined by whether it implements `IValueType` or `IReferenceType`. These are marker interfaces — they have no methods.

```penguin
class ValueClass {
    x: i32;
    y: i32;
    impl IValueType;  // explicitly marked as value type
}

class RefClass {
    data: string;
    impl IReferenceType;  // explicitly marked as reference type
}
```

### Auto-classification

If a class does NOT explicitly implement `IValueType` or `IReferenceType`, the compiler automatically determines its type:

- If **all** fields of the class are value types (value-type primitives — every primitive except `string` —, enums, or classes implementing `IValueType`), the class auto-implements `IValueType`
- Otherwise, the class auto-implements `IReferenceType`

```penguin
class Point {
    x: i32;
    y: i32;
    // All fields are value types → auto IValueType (value type)
}

class Node {
    data: i32;
    next: Node;  // reference type field → auto IReferenceType (reference type)
}

class StrBox {
    s: string;  // string is a reference-type primitive → auto IReferenceType
}
```

A `string` field makes the class reference-like: assigning a `StrBox` shares the object, so writes through one binding are visible through the other.

### `ICopy<T>` — Copy Mechanics

`ICopy<T>` defines **how** a class is copied. It is **separate** from value/reference classification — both value types and reference types can implement `ICopy<T>`.

```penguin
#template(T: type)
interface ICopy {
    extern fun copy(this: T) -> T;
}
```

For **value types** that do not manually implement `ICopy<T>`, the compiler automatically generates an `ICopy<T>` implementation that performs a memberwise copy (via `memcpy`-style struct copy).

For **reference types**, `ICopy<T>` is not auto-generated. A reference type that implements `ICopy<T>` must provide its own deep-copy logic — explicitly, as a `fun copy(this) -> Self` method (inside the class or the impl block). A bodyless `impl ICopy<Self>;` on a class whose fields (transitively) contain reference types is a **compile error** (`E_INTERFACE_IMPL`): without a user-provided `copy`, the call would silently lower to a shallow clone that shares the referenced objects between the original and the copy. Classes whose every field is value-like keep the auto-generated byte-copy.

### Summary of Auto-Generation Rules

| Class explicitly implements | All fields are value types | Compiler adds |
|---|---|---|
| (nothing) | Yes | `IValueType` + `ICopy<Self>` |
| (nothing) | No | `IReferenceType` |
| `IValueType` | — | `ICopy<Self>` (if not manually provided) |
| `IValueType` + manual `ICopy<Self>` | — | (nothing) |
| `IReferenceType` | — | (nothing) |

### Value-Copy Semantics in Practice

Value types (primitives, enums, `IValueType` classes) **copy at every value-model
boundary**; `mut` is a **compile-time permission only** and never changes how a
value is stored, laid out, or shared:

*   **Binding & assignment copy**: `let b = a;` (or `let mut b = a;`) gives `b`
    its own independent copy of the value. Mutating `b` is never visible
    through `a` — regardless of any `mut` on either side.
    ```penguin
    let mut a = new Point(1, 2);
    let mut b = a;   // b is a COPY of a
    b.x = 9;         // writes b's own storage
    print(cast<string>(a.x)); // 1 — a is unchanged
    ```
*   **Parameters copy, receivers alias**: a plain `mut` parameter
    (`fun f(p : mut Point)`) receives a **copy** — `mut` there only permits
    mutating the local copy. The exception is the method receiver: `mut this`
    methods (`fun set(mut this, ...)`) are called on the caller's actual slot,
    so their writes go through (`e.a.increment()` mutates `e`'s payload).
*   **Extraction copies, chain writes address the slot**: extracting an inline
    member (`let q = w.p;`, `let q = o.some;`) produces a copy. Writing through
    the chain (`w.p.x = 42;`, `o.some.x = 9;`, `o.some.increment();`) is
    *lvalue addressing* — it writes directly into the slot inside `w`/`o`
    without an intermediate copy, so the write sticks.
*   **Non-lvalue chain writes are rejected**: if the base of a write chain is a
    temporary (`makeWrap().p.x = 9;`, `list.at(0).x = 9;`,
    `cast<IFoo>(x).v = 9;`), the compiler reports `error[E_MUTABILITY]` — the
    write would land in a discarded copy.
*   **Container elements copy**: `List<T>` element access (`at()`, for-loop
    variables) copies value-type elements (`List<mut T>` and `List<T>` share
    the same element layout for value types). To make a mutation stick, write
    it back explicitly with `set()`.
    ```penguin
    let x : mut Foo = a.at(i).some;
    x.setVal(x.getVal() + 10);
    a.set(i, x);     // without this, the mutation stays in the copy
    ```
*   **Casting a value type to an interface boxes (copies)**:
    `let i : IMyInterface = cast<IMyInterface>(p);` copies `p` into a fresh
    box; later changes to `p` are not visible through `i`. The same applies to
    implicit value-type-to-interface conversions at bindings and call
    arguments.
*   **Recursive value layouts are an error**: a value class/enum whose inline
    field graph contains itself has no finite layout; the compiler reports
    `error[E_SIZE_CYCLE]`. Use a reference type or `Box<T>` for deliberate
    indirection.

## Mutability

Penguin-lang features a strong, explicit, and fine-grained mutability system enforced at compile time. This design aims to prevent accidental mutations and promote safer, more predictable code.

### Variable Declaration and Mutability Keywords
Variables are declared using `let`. There are four declaration forms:

*   **`let x : T = v`**: An immutable binding to an immutable value.
    ```penguin
    let x : i32 = 10; // x is immutable
    x = 20;          // Compile-time ERROR: Cannot reassign immutable variable
    ```
*   **`let x : mut T = v`**: An immutable binding to a mutable value — `mut` goes on the TYPE.
    ```penguin
    let y : mut i32 = 20; // y is mutable
    y = 30;              // OK: Can reassign mutable variable
    ```
*   **`let mut x = v`**: A mutable binding with the type inferred — `mut` goes on `let`, and NO type annotation is allowed.
    ```penguin
    let mut z = 30; // z is mutable, type inferred as i32
    z = 40;        // OK
    let mut z : i32 = 30; // Compile-time ERROR: Cannot use 'let mut' with explicit type specifier
    ```
*   **`let x : !mut T = v`**: Explicitly marks the value as immutable.
    ```penguin
    let w : !mut i32 = 30; // w is explicitly immutable
    w = 40;               // Compile-time ERROR
    ```

### Integer Literal Default Type and Type Inference

An integer literal **without a type annotation is an `i32`**. A literal that does
not fit `i32` falls back to `i64` and then to `u64`, **by value**; a literal that
fits none of the three is a compile error (it is never silently turned into a
float).

```penguin
let a = 5;                        // a : i32
let mut c = 1;                    // c : i32 — so `c = 300;` is legal
let big = 7000000000;             // big : i64  (does not fit i32)
let huge = 18446744073709551615;  // huge : u64 (does not fit i64)
```

Consequences of the rule:

*   **Annotated slots take a literal that fits.** The literal's own i32 default
    does not get in the way: `let x : u8 = 5;` and `let y : i64 = 5;` are both
    legal, and the constant is stored in the declared type. A literal that does
    not fit the declared type is rejected (`let x : u8 = 300;`,
    `let x : i32 = 7000000000;`).
*   **A negated literal is judged by its signed value**: `let x : i8 = -5;` is
    legal, `let x : u64 = -1;` is not.
*   **Mixed-width arithmetic and comparisons unify at the wider type** as long
    as the conversion is a widening (i32 → i64 / u64 / f32 / f64). A `while (i <
    a.size())` loop with an inferred `i : i32` and a `u64` size keeps working.
*   **Float literals are still `f64`** and **char literals are still `char`**.

### Class Member Mutability
Class members can also be declared with `mut` or `!mut`.

*   **Default (Implicit Immutable)**: If a class member is declared without `mut` or `!mut`, its mutability is aligned with its containing object.
    ```penguin
    class MyClass {
        a : i32 = 1; // 'a' is implicitly immutable
    }
    let obj : MyClass = new MyClass();
    obj.a = 2; // Compile-time ERROR: Cannot assign to immutable member
    let obj2 : mut MyClass = new MyClass();
    obj2.a = 2; // OK
    ```
*   **Explicitly Mutable Member**:
    ```penguin
    class MyClass {
        b : mut i32 = 1; // 'b' is explicitly mutable
    }
    let obj : MyClass = new MyClass();
    obj.b = 2; // OK: 'b' is mutable, even if 'obj' is immutable
    ```
*   **Explicitly Immutable Member**:
    ```penguin
    class MyClass {
        c : !mut i32 = 1; // 'c' is explicitly immutable
    }
    let obj : mut MyClass = new MyClass();
    obj.c = 2; // Compile-time ERROR: Cannot assign to explicitly immutable member
    ```

### Mutability and Generics
Mutability can be applied to generic type parameters and members.

*   **Generic Member Mutability**:
    ```penguin
    #template(T: type)
    class Box {
        value : T; // 'value' inherits mutability from 'T'
    }
    initial {
        let b : Box<mut i32> = new Box<mut i32>(1); // 'value' inside 'b' is mutable
        b.value = 2; // OK
    }
    ```
*   **Explicit Mutability for Generic Members**:
    ```penguin
    #template(T: type)
    class Container {
        data : mut T; // 'data' is always mutable, regardless of 'T'
        data2 : !mut T; // 'data2' is always immutable, regardless of 'T'
    }
    initial {
        let c : Container<i32> = new Container<i32>(1);
        c.data = 2; // OK
    }
    ```
*   **Type-argument mutability is part of the type**: `C<mut T>` and `C<T>` are
    different types — the mutability of a type argument participates in the
    specialization identity and in assignment compatibility. Dropping mutability
    (`C<mut T>` → `C<T>`) is allowed; gaining it (`C<T>` → `C<mut T>`) is
    rejected for a reference-type argument and allowed for a value-type
    argument, because a copy cannot reach the shared object. "Value type" here
    is decided deeply: primitives (including `string` and `char`, excluding
    function types) count; an enum counts when every payload type counts; a
    class counts when it is a value class and every field type counts; a
    dependency cycle counts as "not". The top-level mutability of the variable,
    field or return type is not part of the identity. `array<T>` follows the
    same rule with its element as the single type argument: `array<mut T>` is a
    different type from `array<T>` (see *Native Arrays* below).

### Assignment Compatibility
Mutability affects assignment in two independent ways: whether a **binding** may be reassigned, and whether an immutable **value** may be stored into a `mut` reference slot.

*   **Value Types**: Value types are always copied on assignment, so their mutability does not affect assignment compatibility.
    ```penguin
    let a : i32 = 1;
    let b : mut i32;
    b = a; // OK: 'a's value is copied to 'b'
    ```
*   **Reference Types**:
    *   **Reassigning an immutable binding**: not allowed, regardless of the value's mutability. `let b : MyClass` is an immutable binding and cannot be assigned a second time; declare it `let mut b` to reassign it.
        ```penguin
        let a : mut MyClass = new MyClass();
        let b : MyClass;
        b = a; // Compile-time ERROR: 'b' is an immutable binding
        ```
    *   **Storing a mutable value into an immutable slot**: always allowed — dropping mutability narrows the view safely.
        ```penguin
        let a : mut MyClass = new MyClass();
        let b : MyClass = a; // OK: the mutable view is stored as an immutable one
        ```
    *   **Immutable to mutable**: storing an explicitly immutable reference into a `mut` reference slot would "upgrade" it to a mutable view that could then mutate an object the caller holds immutably. The language rule rejects it; a **deep value type** is exempt because it is copied (the deep rule is under *Type Compatibility* below).
        ```penguin
        let a : MyClass = new MyClass();
        let b : mut MyClass = a; // ERROR: immutable reference stored into a mut slot
        b = a;                   // ERROR: same rule
        ```

*   **Enforcement status (in force)**: the `mut`-slot rule is enforced uniformly at **every** storing site — an annotated `let` initializer, an assignment statement, a field or global initializer, a class-field default, a `match` binding, a `return` value (including a code block's trailing expression), and every call-boundary argument slot (ordinary parameters, function-value arguments, constructor arguments, enum payloads). A value whose view is explicitly immutable — an immutable binding, a member read through an immutable base, or a call/`return` result whose declared type is not `mut` — is rejected when stored into a `mut T` slot, unless it is a **deep value type** (a copy cannot reach a shared object). BabyPenguin and EmperorPenguin implement the same rule. When a writable view is genuinely intended, express it in the declaration — a `mut` binding, a field or payload declared `mut`, or a producer returning `mut T`; an explicit `cast<mut T>` is a last resort, not the normal fix. The value slots of `array<mut T>.set` and `create_array<mut T>` obey the same rule (see *Native Arrays*).
*   **Inferred mutable bindings**: `let mut x = f();` infers a mutable slot (`mut T`) from the binding, so a producer whose declared return type is the immutable `T` is rejected exactly like the annotated `let x : mut T = f();`. Write `let x = f();` when only an immutable view is needed, or let the producer return `mut T`.

#### Type Compatibility

When a value is stored into a typed slot — a `let` with an annotation, an assignment statement, a field write, a global or class-field initializer, a function argument, or a `return` — its type must be the slot's type, or **implicitly convertible** to it:

*   **Numeric widening**: a narrower integer to a wider one (`i32` → `i64`), an integer to a float, an integer or `bool` to `string`.
*   **Class to interface**: a class converts implicitly to an interface it implements.
*   **No integer narrowing**: assigning the value of an `i64` variable to an `i32` is a compile error; an explicit `cast` is required.
*   **Integer literals are judged by value**: the literal must fit the destination integer type's range (`let x : i8 = 200;` is a compile error), and one that fits takes the destination's type even though its unannotated default is `i32` (see *Integer Literal Default Type and Type Inference*).
*   **Float and char literals**: a float literal only initializes `float` / `double`; a char literal only `char`.
*   **Type arguments**: the mutability of a type argument takes part in compatibility — `C<mut T>` and `C<T>` are different types. Dropping mutability is allowed; gaining it is rejected for a reference-type argument and allowed for a value-type argument (decided deeply: an enum by all its payloads, a value class by all its fields).

### Function Call Mutability
Function parameters can specify their expected mutability.

*   **Parameter Mutability**:
    ```penguin
    fun foo(a : MyClass, b : mut MyClass) {
        // 'a' is immutable within foo, 'b' is mutable
    }
    initial {
        let x : MyClass = new MyClass();
        let y : mut MyClass = new MyClass();
        foo(x, y); // OK
        foo(y, x); // Compile-time ERROR: Cannot pass immutable 'x' to mutable parameter 'b'
    }
    ```
*   **Argument mutability at every call boundary**: the assignment rule above applies to every argument of every call — a direct call, a method call's explicit arguments, a call through a function value, a constructor argument, and the arguments of a spawned `async` call. An argument whose type is **explicitly immutable** may not be passed to a parameter declared `mut`; dropping mutability (`mut` argument → non-`mut` parameter) is always allowed, and a parameter without `mut` imposes nothing. The one exemption is the same as for assignment and type arguments: a **deep value type** argument is a copy, so the callee's writes can never reach a shared object (`fun bump(n : mut i32)` accepts an immutable `i32`). "Value type" is decided deeply — primitives (including `string` and `char`, excluding function types); an enum when every payload type is a value type; a value class when every field type is a value type. An argument with an **unspecified** (auto) mutability is not rejected. Passing an immutable reference argument to a `mut` parameter is `error[E_MUTABILITY]`.

*   **`this` Mutability in Methods**: Methods can specify mutability of instance (`this`) they are called on.
    *   `fun myMethod(this)`: This method can only be called on immutable or mutable instance. It cannot modify instance.
    *   `fun myMutableMethod(mut this)`: This method can only be called on a mutable instance. It is allowed to modify instance.
    Note the asymmetry with plain parameters: a `mut` **parameter** receives a
    copy of the caller's value (mutating it never escapes the callee), while a
    `mut this` **receiver** is called on the caller's actual object — its
    writes are visible to the caller.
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
        immutable_ex.set_value(1); // Compile-time ERROR: Cannot call mutable method on immutable instance

        let mutable_ex : mut Example = new Example();
        mutable_ex.get_value(); // OK
        mutable_ex.set_value(1); // OK
    }
    ```

## Native Arrays `array<T>`

`array<T>` is a dense native array of one element type — a reference type and a
first-class GC object (precisely traced; see
[EmperorPenguin GC](../impl-notes/29_EmperorPenguinGC.md)). The length is
fixed at creation; arrays nest (`array<array<i32>>` is an array of `array<i32>`
references). A bare `array<T>` is **immutable** by default (like every other
type); writing requires a mutable array view, i.e. a `mut array<T>`.

`array` is a reserved type-constructor name: a user class cannot shadow it,
and a bare `array` without an element-type argument is rejected at type
resolution (`array<T> requires an element type argument`). There is no
postfix array spelling — `mut i32[]` does not parse.

Mutability on an array type has **two independent axes**:

* The prefix on `array<...>` itself (`mut array<T>`) is the **container
  view**. It gates the structural writes (`set`, `fill`) — the array
  reference is what gets replaced.
* The **element type** may carry its own marker: `array<mut T>` is a legal
  type whose element *read view* is mutable. `a.at(i)` on an
  `array<mut T>` returns `Option<mut T>` — a mutable view of the stored
  reference element (value-type elements are still copies) — and
  `iter`/`iter_mut` yield iterators over `mut T`. `array<T>` and
  `array<!mut T>` are the same type: the immutable element view (`!mut` is
  the explicit spelling of the default and prints as `array<T>`).
  `iter_mut()` is gated on THIS axis, not on the container: it is callable
  exactly when the element view is mutable (`array<mut T>`), and rejected
  on `array<T>` regardless of the array binding's own mutability. The
  iterator only reads the array, so `iter_mut()` works through an immutable
  array binding too.

`array<T>` and `array<mut T>` are therefore **different types**. Assigning
one to the other follows the generic type-argument rule
([Mutability and Generics](#mutability-and-generics)): gaining a
mutable element view is allowed for a *deep value-type* element
(`array<i64>` → `array<mut i64>`; `at` yields copies either way) and
rejected for a reference element (`array<RFoo>` → `array<mut RFoo>`).
Container mutability is orthogonal: `let a : array<mut i64>` is an immutable
container of mutable-view elements, so `a.set(...)` is still rejected — the
writer needs `mut array<mut i64>`. Storing an *immutable* `T` into an
`array<mut T>` (`set(i, v)`, `create_array<mut T>(len, v)`) follows the same
immut→mut rule as every other call-boundary argument slot: rejected for a
reference `T` (the array would expose a writable view of a value the source
holds read-only) and exempt for a deep value `T` (copies).

There is no index syntax and no array literal yet — element access goes
through magic methods. The read operations (`at`/`size`/`iter`/`iter_mut`) work
through an immutable array view (a mutable view works too — mut-to-immut
argument passing is legal); `iter_mut` additionally needs a mutable ELEMENT
view (see the two axes above). The structural write operations (`set`, `fill`)
require a **mutable array view** and are rejected at compile time on an
immutable one. What counts is the view's type, not how the receiver is spelled:
a binding, a field, an element read out of another array and a call result are
all judged the same way.

* `a.at(i) -> Option<T>` — read element `i`; out of bounds yields `none`
* `a.set(i, v)` — write element `i`; out of bounds is a no-op (needs a mutable array view)
* `a.size() -> u64` — element count
* `a.iter()` / `a.iter_mut()` — iteration (`for (let x in a) ...`); `iter_mut` needs `array<mut T>`

```penguin
initial {
    let a : mut array<i32> = create_array(5, 0);       // 5 zeros
    a.set(0, 10);
    let first : i32 = a.at(0).some;               // 10 (at returns Option)
    let total : mut i64 = 0;
    for (let v in a) { total += v; }              // iteration

    let row : mut array<i32> = create_array(2, 7);
    let grid : mut array<array<i32>> = create_array(2, row);
    row.set(1, 9);                    // OK: row is a mutable array view
    grid.at(0).some.set(1, 42);       // Compile-time ERROR: grid.at(0).some was read
                                       // out of grid, so its type is grid's element
                                       // type array<i32> — an immutable view

    let b : mut array<i64> = create_array_with(4, fun (i: u64) -> i64 {
        return cast<i64>(i) * cast<i64>(i);       // 0, 1, 4, 9
    });
}
```

Constructors: `create_array<T>(len, fill)` fills every slot with `fill`
(for reference elements this means every slot holds the SAME reference);
`create_array_with<T>(len, f)` initializes slot `i` with `f(i)`. There is
no null array — creation always supplies initial values.

Value-class (ICopy) elements have whole-struct copy semantics: reading an
element copies it out of the slot, writing copies into it. The bound
`let x = a.at(i).some;` on a value-class element owns an independent copy.

## Built-in Data Structures

Penguin-lang provides several built-in data structures.

*   **`Option<T>`**: Represents an optional value. It can be either `some(T)` or `none`. This is used instead of `null` to handle absence of a value safely.
    ```penguin
    #template(T: type)
    enum Option {
        some: T;
        none;
    }
    ```
*   **`Result<T, E>`**: Used for returning and propagating errors. It can be either `ok(T)` or `error(E)`.
*   **`List<T>`**: A growable, heap-allocated list. Element access (`at()`,
    for-loop variables) **copies** value-type elements — write mutations back
    with `set()` (see *Value-Copy Semantics in Practice*).
*   **`Queue<T>`**: A queue.

### Iteration and Element Mutability

The iterator surface answers two independent questions:

* **`iter()` is the read-only path** and works on any container binding (it only
  creates a cursor; it never mutates the container).
* **`iter_mut()` is callable only when the iterator's ELEMENT type is mutable**
  — `List<mut RFoo>`, `array<mut RFoo>`, `std.HashMap<K, mut V>`, or an iterator
  yielding `mut T`. The container binding's own mutability plays no part:
  `let l : List<mut RFoo> = ...; l.iter_mut()` is legal, while a mutable
  `List<RFoo>` binding has no callable `iter_mut()`. The check is made on the
  last type argument of the type `iter_mut()` returns (`_ListIterator<mut RFoo>`,
  `KeyValuePairIterator<K, mut V>`), not on the receiver's type arguments.
* **A for-in loop always desugars to `iter()`.** A mutable iterator must be
  written explicitly: `for (let x : mut RFoo in l.iter_mut())`. A mutable loop
  variable (`let x : mut T` / `let mut x`) is legal over a mutable element view
  or a value-type element (the variable is then a mutable copy) and is a compile
  error over an immutable reference-type element.
* `std.HashMap`'s `KeyValuePair` exposes a read-only `key` and a `value` that
  follows the map's value type argument: on `HashMap<K, mut V>` pairs
  `p.value` is writable, while `p.key = ...` is always rejected.
* The scheduler's `MultiInput` stores its registered sources as mutable element
  views (`mut ISource<T>`), so iterating them through `iter()`/`iter_mut()`
  needs no internal cast.

## `Self` Type
The `Self` keyword can be used in a class or interface to refer to type of current class or interface.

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

## Type Aliases
The `type` keyword can be used to create a new name for an existing type.

```penguin
type MyInt = i32;

let x : MyInt = 10;
```

## Type Checking and Casting
Penguin-lang uses `cast` function for type casting. The `is` keyword is used for type checking.

```
let a : i32 = 1;
let b : f32 = cast<f32>(a);

if (a is i32) {
    // ...
}
```

There are some implicit type casting rules:
 * safe basic type casting, including i32 to i64, f32 to f64, etc.
 * basic type to string casting
 * object to interface casting, if object implements the interface.

```
let a : i32 = 1;
let b : i64 = 2;

b = a; // OK
a = b; // compile error
a = cast<i32>(b); // OK, but may lose data
```

Casting between class/interface types: object → implemented interface is implicit; interface → concrete class requires `cast` (a failed interface downcast raises a runtime error); value type → interface boxes (copies), interface → value type unboxes.
