# match 表达式设计提案

状态：设计稿（未实现）
前置调研：语言设计评审（2026-11-15）中定位的最大单一缺口——代数数据类型"有类型形状、没有消费形状"。
本文所有"现有语法"引述均已在规范（docs/en/specifications/02、06 章）与 `BabyPenguin/Parser/PenguinLang.g4` 中核实。

## 0. 设计目标

给 enum（tagged union）与原始类型一个统一、穷尽性受检的分派表达形式，并让现有三大机制
**原样复用**而非平行新增：

1. **块即表达式**：`if`/`while`/`{}` 都已是表达式（块值 = 尾表达式）→ match 必须也是表达式；
2. **try-bind**：`if (let v := a.some)` 已是 primary 表达式（g4:66）→ 带载荷变体臂的检查+绑定语义与它**完全同构**；
3. **`is` 检查**：`a is Option<i32>.none` 是 equalityOperator（g4:115）→ 无载荷变体臂、守卫、短名解析规则与它对齐；
4. **实现走 desugar**：match 在语法层脱糖为 try-bind / is / if 链，两个编译器（BabyPenguin、EmperorPenguin）
   的语义层、IR、LLVM 发射**零改动**；新增的只有一个静态穷尽性检查器。

历史注脚：`PenguinLang.g4:303` 有一条被注释的 `'switch' '(' expression ')' statement` 预留——
这个位置一直空着，本提案把它填上，但选 `match` 而非 `switch`（见 §9 决策 1）。

## 1. 语法

### 1.1 文法（增量，加入 PenguinLang.g4）

```
// statement 列表（g4:271）增加一条
matchStatement: matchExpression;

// primaryExpression 备选（g4:3）增加一条 —— match 是表达式
matchExpression:
    'match' '(' expression ')' '{' matchArm+ '}';

matchArm:
    matchPattern ('if' '(' expression ')')? '=>' expression ';';

matchPattern:
    literalPattern
    | variantPattern
    | wildcardPattern
    | bindingPattern
    | orPattern;

literalPattern: Constant | StringLiteral | boolLiteral;

// 无载荷变体: none / JsonValue.json_null
// 带载荷变体: some(v) / some(mut v) / some(_) / JsonValue.json_bool(b)
// 前缀部分复用 identifierWithGeneric（g4:79），因此 Option<i32>.some(v) 也合法
variantPattern: identifierWithGeneric ('.' identifier)? ('(' bindingPattern | wildcardPattern ')')?;

wildcardPattern: '_';

// 非变体名的裸标识符 = 绑定整个 scrutinee 值；mut 前缀 = 可变绑定
bindingPattern: 'mut'? identifier;

// V1：仅无载荷变体与字面量之间可 or（不允许携带绑定）
orPattern: (literalPattern | variantNoPayload) ('|' (literalPattern | variantNoPayload))+;
```

词法零改动：`match` 成为新的保留字；`=>` 当前未被占用；`_` 已是合法 Identifier
（`Nondigit: [a-zA-Z_]`，g4:374），通配语义由语义层特判，**同时禁止 `_` 作为绑定名**。

### 1.2 形状示例

```penguin
// enum 分派（变体短名；scrutinee 类型已知时无需限定）
let s : string = match (v) {
    json_null       => "null";
    json_bool(b)    => if (b) { "true" } else { "false" };
    json_int(t)     => t;
    json_float(t)   => t;
    _               => "other";
};

// 原始类型字面量分派（取代 ASCII 码 if 瀑布，json.penguin:427 一带的真实场景）
match (peek_code()) {
    123 => parse_object();    // '{'
    91  => parse_array();     // '['
    34  => parse_string();    // '"'
    _   => parse_atom();
}

// or 模式 + 守卫 + fallthrough
match (lexeme) {
    "true" | "false"      => emit_bool();
    t if (is_keyword(t))  => emit_kw(t);
    t                     => emit_ident(t);    // 裸绑定臂：绑定整个 scrutinee，兜底穷尽
}

// 语句位置（值丢弃），臂体是块
match (this.front) {
    some(node) => {
        let v = node.value;
        this.front = node.next;
        return v;
    };
    none => panic("dequeue on empty queue");
}
```

## 2. 模式种类与语义（V1 全集）

| 模式 | 形式 | 语义 |
|---|---|---|
| 字面量 | `123`、`"abc"`、`true`、`'{'` | 与 scrutinee 用 `==` 比较（原始类型/bool/char/string 的 `==` 已存在） |
| 变体（无载荷） | `none`、`JsonValue.json_null` | 同 `x is JsonValue.json_null`；完整路径与短名等价 |
| 变体（带载荷） | `some(v)`、`some(mut v)`、`some(_)` | 变体命中后，把载荷绑定到 `v`（`_` 丢弃）；`mut v` 为可重绑的可变绑定（等价 `let mut v = x.some;`） |
| or | `a | b`、`1 | 2 | 3` | 任一成员命中即命中；V1 成员限定为无载荷变体或字面量 |
| 通配 | `_` | 恒命中，不绑定 |
| 裸绑定 | `t`、`mut t` | 恒命中，绑定整个 scrutinee 拷贝 |

关键规则：

- **变体名优先**：裸标识符若与 scrutinee 类型的某个变体名相同，它是变体模式而非绑定
  （Rust 同款规则）。因单个 enum 内变体名唯一、scrutinee 静态类型唯一，解析无歧义；
  在文档中显式写明。
- **载荷绑定的可变性与共享**（与 enum 赋值语义严格一致，spec 06 §Classification）：
  - 载荷为**值类型**（bool/i64/…/内嵌 enum）→ 绑定是**拷贝**；`mut v` 可改的是局部拷贝，不影响 scrutinee；
  - 载荷为**引用类型**（class/string/array）→ 绑定**共享同一对象**；通过绑定调用 `mut this` 方法、写 `mut` 字段的效果作用于原对象（例 1.2 第四个示例依赖此语义：`node.next` 修改的是队列里的真实节点）。
  - V1 不提供绑定上的类型注解（`some(v: i32)` 不支持）——scrutinee 类型已决定载荷类型，注解只添噪声。
- **守卫**：`if (guard)`，复用 `if` 关键字与括号习惯；**守卫可以引用本臂绑定**（这是守卫的
  核心价值：`json_float(t) if (t.find("e") >= 0)`）。守卫求值失败 → **fallthrough 到下一臂**，
  这是 match 与 if 链的本质区别，也是 §4 穷尽性规则中"守卫臂不贡献覆盖"的原因。
- **scrutinee 求值一次**：desugar 为隐藏不可变局部（`let $m = e;`），所有臂与守卫读 `$m`。
  副作用只发生一次；臂内对原表达式的写（如 `this.front = ...`）不影响 `$m`——enum 是值类型，
  `$m` 是 tag+payload 的独立拷贝（payload 引用照常共享）。
- **scrutinee 类型限制（V1）**：enum 类型，或原始类型/bool/string（字面量模式）。
  接口类型、class 类型 → 编译错误（类型分派见 §8 V2）。

## 3. 绑定作用域

- 绑定只在**本臂**（含守卫）内可见，臂与臂之间互不可见，臂结束即失效；
- 绑定可遮蔽外层同名（与块词法一致）；
- 同一臂内重复绑定名（V2 嵌套模式前基本不会发生，or 模式已禁止绑定）→ `E_DUPLICATE_PATTERN_BINDING`。

## 4. 穷尽性与可达性检查

match 落地的核心价值就在这两个静态检查，规则刻意保持简单可靠：

1. **覆盖计算**：设 scrutinee enum 的变体全集为 V。每个**无守卫**臂贡献覆盖集 C：
   - 变体臂：`{该变体}`；or 臂：成员并集；`_`/裸绑定臂：V（全贡献）；
   - **带守卫的臂贡献 ∅**（守卫可能失败，不能依赖）；
   - 字面量臂对 enum scrutinee 是 `E_PATTERN_TYPE_MISMATCH`。
2. **穷尽性**：`⋃ C = V` 通过；否则 `E_MATCH_NOT_EXHAUSTIVE`，错误信息列出**缺失的变体名清单**。
   - 语句位置**同样强制**（与表达式位置无差别）——不想处理就写 `_ => {}`，一行成本换显式。
3. **原始类型 scrutinee**：必须有 `_` 或裸绑定臂；bool 例外（`true` + `false` 即穷尽）。
4. **可达性**：无守卫臂的 C 若已被之前无守卫臂的并集完全覆盖 → `E_UNREACHABLE_MATCH_ARM`
   （错误而非警告——静态可判的永不可达在模式语言里一律按错误处理；重复字面量同罪）。
   守卫臂永不判不可达（守卫成败运行期才知）。

示例：

```penguin
match (v) {
    json_int(t) if (is_canonical(t)) => a(t);   // 守卫臂，不贡献覆盖
    json_int(t)                       => b(t);   // 可达（上臂有守卫）
    _                                 => c();    // 可达，穷尽
}
match (v) {
    some(x) => f(x);
    none    => g();
    // 穷尽 ✓（Option 两变体全覆盖）
}
```

## 5. 类型规则

- **match 表达式的类型**：所有臂体类型必须兼容——与 if 表达式同一条规则
  （spec 02 §if："The branches of an if-expression must have compatible types"）。
- 全部臂体为 void → match 类型为 void（语句位置常态）。
- 臂内 `return`/`break` 照常生效（臂体就是普通块/表达式），该臂不参与值类型合成——同 if。
- scrutinee 为表达式位置的任意表达式，**包括含 `wait` 的**（`match (wait ev) { ... }`）：
  挂起点发生在 scrutinee 求值处，臂体内另算——与 `if (wait ...)` 一致，无新增规则。

## 6. desugar 与实现路径

**推荐：syntax 层 AST→AST 脱糖**（parse 之后、语义分析之前），两个编译器只共享一份模式
语义定义，语义层之后的全部管线不动。

```
match (e) { P1 if g1 => b1;  P2 => b2; ... Pn => bn; }
```
脱糖为块表达式（`$m`、`$k` 为防冲突隐藏名，EP 侧复用现有 unique-name trampoline 机制）：

```penguin
{
    let $m = e;
    <arm(1, $m)>
}
```
其中 `<arm(k, $m)>` 递归展开（NEXT 即下一臂，末臂由穷尽性保证兜底）：

| 臂形状 | 展开 |
|---|---|
| `some(v) => b`（无守卫） | `if (let v := $m.some) { b } else { NEXT }` —— **try-bind 原样复用**：检查+绑定一个结构完成 |
| `some(mut v) => b` | `if ($m is T.some) { let mut v = $m.some; b } else { NEXT }` |
| `some(_) => b` | `if ($m is T.some) { b } else { NEXT }` |
| `none => b` | `if ($m is T.none) { b } else { NEXT }` |
| `a \| b => x` | `if ($m is T.a \|\| $m is T.b) { x } else { NEXT }` |
| 字面量 `l => b` | `if ($m == l) { b } else { NEXT }` |
| `t => b`（裸绑定） | `let t = $m; b`（无 else，恒命中） |
| 带守卫臂 `P if g => b` | P 的展开中，`{ b }` 变为 `{ if (g) { b } else { NEXT } }`（绑定在 g 作用域内，g 假 → fallthrough） |

要点：

- 守卫的 fallthrough 通过**嵌套 else**表达，臂链编译为 O(臂数) 深度的嵌套 if——与手写
  else-if 链完全相同，IR（`BR_COND` 链）与 LLVM 发射零新指令；EP 侧 enum 模式的
  ISENUM/RDENUM 已就绪。
- 穷尽性/可达性检查器是**独立的小型静态 pass**，在脱糖**之前**对原始 match 运行
  （这样错误信息携带模式源位置，而不是指向脱糖产物）；它只依赖 scrutinee 的静态类型
  和 enum 定义，不需要完整语义分析——可直接放进两个编译器的语义前端早期阶段。
- BabyPenguin（ANTLR）与 EmperorPenguin（手写 lexer/parser）各加同构的 parser 规则；
  脱糖逻辑两边语义等价（文法相同、规则表相同），测试矩阵跑双编译器对拍（`Tests/*.md`
  Apply To 按惯例：BabyPenguin + Pass1 起步，EP 各 pass 就绪后扩列）。

## 7. 与既有机制的关系（规范改写点）

| 机制 | 改动 |
|---|---|
| `is` | 保留不变。单变体检查仍是它最顺手的形式；规范 02 章 "Pattern Matching by Hand" 章重写为 "Pattern Matching"（match 主文 + is/try-bind 作为轻量形式保留） |
| try-bind | **语义与实现均不变**。规范中将其表述为"双臂 match 的语法子集"：`if (let v := a.some) B else E` ≡ `match (a) { some(v) => B; none => E; }`。方向是概念统一，不是实现合并（它已经是最简形态） |
| if 表达式 | 不变；match 臂体的类型兼容规则直接引用 if 的同款条款 |
| enum 相等 | 本提案不修 `==`（仍按 spec 06 建议走 `cast<string>`）。但字面量臂的 `==` 依赖原始类型相等；enum 结构相等列为 §8 V2 配套项 |
| 错误码 | 新增 `E_MATCH_NOT_EXHAUSTIVE`、`E_UNREACHABLE_MATCH_ARM`、`E_PATTERN_TYPE_MISMATCH`（变体不属于 scrutinee 类型 / 字面量臂用于 enum / or 成员带载荷）、`E_DUPLICATE_PATTERN_BINDING`、`E_MATCH_SCRUTINEE_NOT_MATCHABLE`（接口/class scrutinee）。BabyPenguin `ErrorCode.cs` 与 EP `src/project/ErrorCode.penguin` 双侧同步 |

兼容性：`match` 保留字化。落地前 grep 全库（BabyPenguin、EmperorPenguin、Tests、Examples）
确认无 `match` 用作标识符（初步抽查 stdlib/编译器源码未见使用）；`_` 不改词法，仅在模式
位置获得通配语义并禁止作绑定名。

## 8. 明确排除（V1 不做）与 V2 展望

V1 刻意收敛到"字面量、变体+单层绑定、or、通配、裸绑定、守卫 + 穷尽性"——先把手写
`is` 瀑布（json.penguin:288-312 八连 if、编译器 lam_visit_expr 十七连 if）和 `.some`
裸解这两类最痛的场景做扎实。排除项：

- **嵌套模式**（`some(some(v))`、`json_object(p"name")`）：desugar 天然递归可扩，但穷尽性
  要算笛卡尔积，V2 单独设计；
- **`@`/组合绑定**（`x @ some(v)`）：裸绑定臂 + is 已可覆盖大部分需求；
- **类型模式**（`is Foo =>`）：牵涉接口 boxing/unboxing 语义（spec 07 §Primitive Interfaces
  的 immediate-call 限制），`_ if (x is IFoo) => ` 守卫写法 V1 已可用；
- **range 模式**（`0..9`）：语言尚无 range 字面量语法（`range()` 是函数），不抢跑；
- **enum 结构相等 `==`**：match 的近亲补全，V2 一并提案；
- **绑定 or / 守卫 or**。

## 9. 设计决策记录

| # | 岔路 | 备选 | 决定 | 理由 |
|---|---|---|---|---|
| 1 | 关键字 | `match` / `switch` | `match` | g4:303 虽有 switch 注释预留，但 switch 携带 C 直落/fall-through 心智；match 与本语言 enum/Option 的 Rust 血统一致，且从第一天就是穷尽受检的表达式 |
| 2 | 臂分隔符 | `,`（Rust） / `;` | `;` | enum 变体声明行（`json_bool: bool;`，g4:257）就是分号分隔——match 臂与之同构；且与语句习惯一致，多行一臂是常态 |
| 3 | 臂箭头 | `=>` / `->` / `:` | `=>` | `->` 已被函数/lambda 返回类型占用，同字符易混；`:` 与声明冲突；`=>` 未占用且与 `->` 一字符之差视觉可辨 |
| 4 | 守卫关键字 | `if (g)` / `when (g)` | `if (g)` | 复用现有关键字与"条件必带括号"的既有习惯，不新增词汇 |
| 5 | 穷尽性 | 强制 / 语句位置豁免 | 一律强制 | 穷尽性检查正是修"漏分支静默默认值"（JsonValue::as_bool 类 bug）的核心价值；`_ => {}` 是显式兜底出口 |
| 6 | 实现路径 | 语义层新 Bound 节点 / syntax desugar | desugar | try-bind + is + if 链的语义已被双编译器完全实现并测试；desugar 让 match 免费获得两套后端，唯一新增物是静态检查器 |
| 7 | or 范围 | 任意 or / 仅平铺无载荷 | 平铺无载荷 | 穷尽性算法完全同构（臂贡献集从元素变并集），排除绑定后无命名歧义；带载荷 or 等嵌套模式一起 V2 |
| 8 | 变体名拼写 | 仅短名 / 仅完整路径 / 双支持 | 双支持 | `is` 现状要求完整路径（迁移顺滑）；短名是 match 的日常形态（`none` vs `Option<i32>.none`）；文法上 identifierWithGeneric 已支持前缀 |
| 9 | 绑定可变性 | 无 / `mut v` 前缀 / `let mut` 前缀 | `mut v` 前缀 | 与 for-in 的 `let mut item` 同词序；模式内无 `let` 位置，前缀最简 |
| 10 | scrutinee 类型面 | 任意 / enum+原始 / 仅 enum | enum+原始 | 字面量臂直接消灭 ASCII 码瀑布（json.penguin:427）；class/接口分派有 boxing 语义牵连，V2 |

## 10. 测试草案（Tests/*.md，落地时按 Tests/Readme.md 格式展开）

| 用例 | 意图 |
|---|---|
| `PatternMatchTest/MatchExhaustiveEnum` | 全变体覆盖 + 表达式取值 |
| `PatternMatchTest/MatchGuardFallthrough` | 守卫失败落入后续臂 |
| `PatternMatchTest/MatchGuardSeesBinding` | 守卫引用本臂绑定 |
| `PatternMatchTest/MatchOrPattern` | 无载荷 or + 字面量 or |
| `PatternMatchTest/MatchWildcardAndBindingArm` | `_` 与裸绑定臂兜底 |
| `PatternMatchTest/MatchRefPayloadShares` | 引用载荷绑定共享原对象（mut this 方法可见） |
| `PatternMatchTest/MatchValuePayloadCopies` | 值载荷绑定是拷贝，`mut v` 不影响 scrutinee |
| `PatternMatchTest/MatchScrutineeEvaluatedOnce` | scrutinee 副作用只发生一次 |
| `PatternMatchTest/MatchLiteralDispatch` | i64/string/bool/char 字面量臂 |
| `PatternMatchTest/TryBindMatchParity` | `if (let v := a.some)` 与对应双臂 match 输出逐字节一致 |
| `PatternMatchTest/MatchNotExhaustive`（负例） | 缺臂报 E_MATCH_NOT_EXHAUSTIVE，错误信息含缺失变体名 |
| `PatternMatchTest/MatchUnreachableArm`（负例） | 被遮蔽臂 / 重复字面量报错 |
| `PatternMatchTest/MatchBadPattern`（负例） | 字面量臂用于 enum、or 成员带载荷、`_` 作绑定名 |

## 11. 落地顺序建议

1. 文法 + desugar（BabyPenguin 先行，`--compilers babypenguin` 快速环验证正例/负例）；
2. 穷尽性/可达性检查器（双侧 ErrorCode 同步）；
3. EmperorPenguin 手写 parser 同构规则 + 同一 desugar 规则表；
4. 规范改写：02 章 "Pattern Matching by Hand" → "Pattern Matching"，06 章 "Checking an enum"
   增 match 短节 + try-bind 子集表述（docs/en 与 docs/zh 双树同步，文件名一致）；
5. 用 match 改写 stdlib 三处示范点（json.penguin as_bool/_parse_value、utils.penguin Queue.dequeue），
   冻结 `.some` 裸解增量——新代码 match 优先。
