# match 表达式实现计划

状态：计划稿（待执行）
设计依据：`.agents/plans/match-expression.md`（语法/语义/穷尽性规则以它为准）
调研基准：两侧插入点已核实到文件:行号（2026-11-15，本文件所有锚点来自实读）

## 0. 总策略：两侧同构的"绑定期重写"

**核心路线**：match 不新增任何 Bound/IR 节点。两侧都在**语义绑定入口**截获 match
syntax 节点 → 先绑定 scrutinee 拿到类型 → 解析模式（短名→变体）→ 跑穷尽性/可达性检查
→ **在内存中构造等价的 if / try-bind / is / == 语法子树** → 递归喂回现有的绑定函数。
之后的所有管线（IR、两个 backend、LLVM 发射、GC、优化）零改动。

**为什么不脱糖得更早**（这是本次最重要的技术决策）：

- 短名模式（`none`、`json_bool(b)`）必须知道 scrutinee 的枚举类型才能解析成完整变体路径；
  纯语法层（BP 的 `06_SyntaxRewriting`、EP 的 `MetaRewriter.run_prepass`）拿不到类型信息；
- 绑定期重写两侧都有现成先例：BP `SemanticPass/06_SyntaxRewriting.cs` 的
  RewriteLambdaFunction/RewriteGenerator（TraverseChildren + ReplaceChild + FromString 合成节点、
  重跑 `ElaborateLocalSymbol`）；EP `SemanticBindExpressions.penguin:174-199` 的 lambda 脱糖
  （`mk_member_call_expr/mk_assign_stmt/mk_block_expr` 构造工具）。match 只是同一手法在
  "类型已知之后"的应用；
- 语义层之后的所有穷举点（EP 的 `is BoundExpression.xxx` 分发、BoundTreePrinter、
  IncrementalSession 等）一律不用动。

## 1. 阶段划分与依赖顺序

```
阶段0 分支准备（分钟级）
  └─ 阶段1 BabyPenguin 全量实现 ──验证：--compilers babypenguin 全绿
       └─ 阶段2 EmperorPenguin 实现 ──验证：--compilers babypenguin,pass1 全绿
            └─ 阶段3 make bootstrap + 全矩阵 + Apply To 扩列 Pass2/Pass3
                 └─ 阶段4 文档（双语）+ stdlib 示范改写（可选收尾）
```

顺序刚性：**EP 的 pass1 由 BabyPenguin 编译**（Makefile L262-270，`$(BS)/pass2.ll` 依赖
`$(BABY_CS) $(EP1_SRC)`），所以 BabyPenguin 的 match 支持必须先落地——这同时意味着
阶段 1 完成后 EP 编译器源码自身也可以开始使用 match（dogfood 留到阶段 4 之后）。
EP 实现阶段自身**不**在 `src/**` 里写 match（保持 pass1 链对新语法的零依赖，减少变量）。

---

## 2. 阶段 1 — BabyPenguin（C#）

### 2.1 语法与构建（4 个文件）

| 步骤 | 文件:锚点 | 内容 |
|---|---|---|
| 1 | `BabyPenguin/Parser/PenguinLang.g4:3` | `primaryExpression` 增加备选 `matchExpression`；新增规则 `matchExpression: 'match' '(' expression ')' '{' matchArm+ ';'` 等（照设计文档 §1.1 文法；关键字用内联字面量 `'match'`，本 g4 无词法关键字层）。`dotnet build BabyPenguin` 自动再生 ANTLR 代码（csproj Antlr4BuildTasks，无独立命令） |
| 2 | 新建 `Parser/SyntaxNodes/MatchExpression.cs` | 节点类：`Scrutinee`、`Arms: List<MatchArm>`；`MatchArm`：`Pattern`（MatchPattern 节点：字面量值 / 变体路径+可选绑定 `mut` 标记 / or 成员列表 / 通配 / 裸绑定，含 `IsMutBinding`）、`Guard`、`Body: CodeBlockExpression`、`Location`。override `Build()` 匹配 `MatchExpressionContext`（照 `IfExpression.cs:9-35` 模式） |
| 3 | `Parser/SyntaxNodes/PrimaryExpression.cs:38/54/148/197/215` | `PrimaryExpression.Type` 枚举加 `MatchExpression`，Build 分发 / GetEffectiveExpression / IsSimple / BuildText 四处 switch 各加一臂 |
| 4 | `Parser/ErrorCode.cs` | 新增（与 EP 同名同步，见 §4.3）：`E_MATCH_NOT_EXHAUSTIVE`、`E_UNREACHABLE_MATCH_ARM`、`E_PATTERN_TYPE_MISMATCH`、`E_DUPLICATE_PATTERN_BINDING`、`E_MATCH_SCRUTINEE_NOT_MATCHABLE` |

### 2.2 绑定与重写（1 个文件为主）

新增 `Semantic/MatchRewriter.cs`（纯静态帮助类，两个编译器共用逻辑的 BP 版）：

```
TryRewriteMatch(MatchExpression m, ICodeContainer c, IType scrutineeType)
    -> IfExpression?          // 成功返回重写后的 if 链根；pattern 有语义错误时 throw/记录
```

重写规则逐条对应设计文档 §6 的表（`some(v)` → `if (let v := $m.some)`；无载荷变体 →
`$m is <FullEnumPath>.<variant>`；or → `||` 链；字面量 → `==`；裸绑定 → 直接 let；
守卫 → 条件 `LogicalAnd`（变体命中）或在 then 块内嵌 `if (guard) body else NEXT`）。
要点：

- **短名解析**：`scrutineeType` 是 `IType`，从其 EnumSymbol 取变体表；`some(v)` 的载荷
  绑定**无需类型**（memberAccess `.some` 绑定期自解析），无载荷变体在重写时补全为完整路径；
- **$m 不必是变量**：BP 是寄存器 VM，`AddExpression(scrutinee)` 返回的 symbol 在整个函数
  内有效，直接作为 $m 引用（见 §2.3 的调用时序）；合成子树里的引用用
  `Identifier`/`MemberAccessExpression` 节点指向它（照 `06_SyntaxRewriting.cs:401-405` 的
  `FromString` 合成惯例，注意 FromString 文本需含 symbol 文本形式）；
- **合成节点作用域**：try-bind 生成的条件节点会被 `AddGeneralTryBind`（ICodeContainer.cs:1616）
  以目标块 `BlockScopeId` 注册 pattern 变量（:1575 先例）——重写出的 if/块沿用现有路径，
  无需自建 scope；但**手工 new 的 CodeBlockExpression 若直接走 codegen 需设置 ScopeId**
  （`RewriteAsyncExpression` 的教训，06:493-503 注释）——优先走 FromString 合成规避。

挂接点（`Semantic/SemanticInterface/ICodeContainer.cs`，两处 switch 各加一个 case）：

| 挂接点 | 锚点 | 行为 |
|---|---|---|
| `AddExpression` | :2956（switch 内，TryBind case :3057 旁） | case `MatchExpression`：①`AddExpression(Scrutinee)` 得 symbol+类型；②`TryRewriteMatch`（内部先跑穷尽性/可达性检查，错误 `throw new BabyPenguinException(msg, loc, ErrorCode.E_…)`，模式照 :1540/:1567）；③对返回的 if 链递归 `AddExpression` |
| `ResolveExpressionType` | :1807（TryBind case :1812 旁） | case `MatchExpression`：与上面共用的 memoize——在 MatchExpression 节点上缓存重写产物（节点加一个非序列化字段），类型 = 对重写 if 链递归 `ResolveExpressionType`；两个入口只会真正重写一次 |

### 2.3 穷尽性/可达性检查器（放 `MatchRewriter` 内）

纯静态、无 IR 依赖：输入 = scrutineeType 的变体全集 + 各臂（模式种类 + 有无守卫），
输出 = 覆盖判定/缺失变体清单/不可达臂清单。规则 = 设计文档 §4（守卫臂贡献 ∅；
无守卫臂被前臂并集完全覆盖 → 不可达；字面量臂仅限原始类型 scrutinee；bool 的
true/false 穷尽特例）。

### 2.4 阶段 1 验证

```bash
dotnet build BabyPenguin
# 快速语义冒烟（Tests/MatchTest/*.md 先落 6-8 条核心正负例，Apply To: BabyPenguin）
dotnet run --project Tests/PenguinTestRunner.csproj -- --filter MatchTest/* --compilers babypenguin | tee build/logs/match-bp.log
# 回归
dotnet test BabyPenguin.Tests | tee build/logs/match-bp-unittest.log
dotnet run --project Tests/PenguinTestRunner.csproj -- --compilers babypenguin | tee build/logs/match-bp-all.log
```

`BabyPenguin CS` backend（`--backend=cs`）零改动自动受益（重写在语义层，backend 无关）；
测试 Apply To 里加 `BabyPenguin CS`。

---

## 3. 阶段 2 — EmperorPenguin（PenguinLang）

### 3.1 前端（4 个文件 + 1 新文件）

| 步骤 | 文件:锚点 | 内容 |
|---|---|---|
| 1 | `src/ast/Token.penguin` | TokenType 枚举：`Match;`（L77 `If;` 附近）、`FatArrow;`（L47 `EqualEqual;` 附近） |
| 2 | `src/ast/Lexer.penguin` | ① 关键字块照 L431-436 五行模式（`match_keyword` L873-888 已通用，`starts_any_keyword` 无需改——`m`(109) 已落在 L867 的 108-112 区间）；② `match_string("=>")` 块插在 `==`(L449-454) 之后、单字符 `=`(L665) 之前（无最长匹配冲突，`=`(61) 不在关键字守卫区） |
| 3 | `src/ast/Parser.penguin` | `parse_matchExpression` 插在 L342（parse_ifExpression 之后）：`match ( expr ) { arm+ }`；arm = pattern（字面量 / `identifierWithGeneric ('.' ident)?` / `_` / `mut? ident` / or）+ 可选 `if '(' expr ')'` + `FatArrow` + body（`parse_expression`，块自然覆盖）+ `Semicolon`。分发点：`parse_primaryExpression` L135 区加 `TokenType.Match`；`parse_codeBlockExpression` L379/L385 两处 token 列表加 `Match`；`parse_statement`（L1771-1881）验证 else 兜底到表达式语句即可覆盖语句位置（不行再加显式分支） |
| 4 | `src/ast/AST.penguin` | `enum Expression` 加变体 `match_expr: MatchExpression;`（L535-585）+ `build_text()` 链（L559-584）加一臂；`class MatchExpression`（照 `TryBindExpression` L356-372 样板，带 `location`）、`class MatchArm`、`enum MatchPattern`（ADT 风格：`literal: Literal`、`variant: string`（完整路径，由 parser 直接拼好）、`payload_bind: string`、`payload_mut: bool`、`wildcard`、`bind: string`、`bind_mut: bool`、`or: _utils.List<MatchPattern>`——或独立小类，按文件内现有风格取齐） |
| 5 | `src/ast/Formatter.penguin:422` | `space_before_lparen` 硬编码表加 `"match"`（保持 format 输出一致） |

### 3.2 bound 层（1 新文件 + 2 处挂接）

新建 `src/bound/SemanticBindExprMatch.penguin`（per-concern 拆分惯例，类 `BindExprMatch`，
持有 `owner` 回引用，照 BindExprCastNew 模式）：

```
fun bind_match(mut this, expr: Expression, scope: mut BoundScope) -> Option<BoundExpression>
```

流程：①`owner.<...>.bind_expression(scrutinee)` 得 `bound_type`；②解析模式（BoundType →
enum 定义 → 变体表，短名补全；引用 `analyze_try_bind` 同款判定）；③穷尽性/可达性检查
（`owner.model.report_error(new ErrorCode.E_…(), msg, loc)`，SemanticModel.penguin:602 签名）；
④用 `mk_*` 工具（SemanticBindExpressions.penguin:174-199 现成）构造嵌套 `Expression.if_expr`
链——**条件为 try_bind 的 if 会自动转投 `bind_try_bind_if_expr`**（SemanticBindExprLiteral.penguin:501
的现有特判），`$m` 是真实局部（照 `prepend_try_bind_let`，SemanticBindExprCastNew.penguin:66-86
先例注入外层块）；⑤对链根递归 `bind_expression`。

挂接：`src/bound/SemanticBindExpressions.penguin:101-124` 的 `bind_expression` 分发加
`expr is Expression.match_expr → owner.match.bind_match(...)`（照 :102 if_expr/:123 try_bind 邻样）。

源集注册（AGENTS.md 硬性要求，新 bound 文件三处同步）：
`EmperorPenguinPass1.penguins`、`EmperorPenguinPass2.penguins`、`EmperorPenguinLib.penguins`。
Makefile 的 `EP1_SRC/EP2_SRC`（L214-218）经 `proj_sources` 自动纳入依赖，无需改 Makefile。

### 3.3 错误码同步

`src/project/ErrorCode.penguin`（L6 起，与 `BabyPenguin/Parser/ErrorCode.cs` 双侧一致的
头部约定）加同 §2.1 的五个码，两文件同一次提交内同步。

### 3.4 阶段 2 验证（pass1 快速环，不需要 bootstrap）

```bash
# pass1 = BabyPenguin(CS backend) 跑 EP 源码 —— EP 源码自身未用 match，链路安全
dotnet run --project BabyPenguin -- --backend=cs EmperorPenguin/EmperorPenguinPass1.penguins -- --help
dotnet run --project Tests/PenguinTestRunner.csproj -- --filter MatchTest/* --compilers babypenguin,pass1 | tee build/logs/match-ep-pass1.log
```

MatchTest 全部用例 Apply To 扩为 `BabyPenguin, BabyPenguin CS, EmperorPenguin Pass1`。
两侧输出逐字节一致是硬指标（byte-exact，runner 自带）。

---

## 4. 阶段 3 — bootstrap 与全矩阵

```bash
make bootstrap | tee build/logs/match-bootstrap.log    # pass2..pass5 + md5 收敛（~4-5 分钟量级，见 bootstrap-timing 记录）
dotnet run --project Tests/PenguinTestRunner.csproj -- | tee build/logs/match-full.log   # 全矩阵（BabyPenguin+CS+Pass1/2/3）
make test TEST_ARGS="--filter MatchTest/*"             # 经 Makefile 走一遍
dotnet test | tee build/logs/unittest.log              # BabyPenguin.Tests + EmperorPenguin.Tests
```

- MatchTest Apply To 最终扩列 `EmperorPenguin Pass2, Pass3`；
- **不改 std/c、不动 C 运行时**（match 纯前端），无 `改 C 运行时必须验 release_win` 的触发条件；
  但按 EP 链接默认惯例跑一次 `make release_win` 冒烟（防止任何 `.ll` 形状意外）；
- `--probe` 跑一次 MatchTest/* 全编译器对拍，确认无 Apply To 漏标。

## 5. 阶段 4 — 文档与示范（收尾）

1. 规范改写（penguinlang-doc skill，双树同名同步）：
   `docs/{en,zh}/specifications/02_BasicExecutionFlow.md` ——"Pattern Matching by Hand"
   重写为 "Pattern Matching"（match 主文 + is/try-bind 保留为轻量形式，try-bind 表述为
   双臂 match 的语法子集）；`06_Enum.md` ——"Checking an enum" 增 match 小节；
   两处 `SUMMARY.md` 无需动（无新页）；
2. `README.md`/`README.zh-CN.md` 特性行若列 "no match" 类限制则更新（先 grep 确认）；
3. stdlib 示范改写（独立小提交，验证器跑 MatchTest + 受影响模块的既有测试）：
   `std/penguin/json.penguin` 的 `as_bool`（:133-138）与 `_parse_value` 的 ASCII 瀑布、
   `src/utils.penguin` 的 `Queue` 出队路径 —— 逐处改写 + 全套回归。
   注意：stdlib 进 std dyn-lib，改 `std/penguin/*` 会触发 bootstrap std 重建（增量，
   未改的 `.penguins` 不重编）。

## 6. 测试矩阵（Tests/MatchTest/，按 Tests/Readme.md 格式）

正例（预期 Apply To 全列）：

| 用例 | 验证点 |
|---|---|
| `MatchEnumExhaustive` | 全变体覆盖 + match 作表达式取值 |
| `MatchGuardFallthrough` | 守卫失败落入后续臂 |
| `MatchGuardSeesBinding` | 守卫引用本臂绑定 |
| `MatchOrPattern` | 无载荷变体 or + 字面量 or |
| `MatchWildcardAndBindArm` | `_` 与裸绑定兜底 |
| `MatchRefPayloadShares` | 引用载荷绑定共享（臂内改对象，外部可见） |
| `MatchValuePayloadCopies` | 值载荷 `mut v` 只改局部拷贝 |
| `MatchScrutineeEvaluatedOnce` | scrutinee 副作用仅一次 |
| `MatchLiteralDispatch` | i64/string/bool 字面量臂（char 见 §7 风险 5） |
| `MatchStatementPosition` | 语句位置 + 块臂 + return/break |
| `MatchFullAndShortPath` | `Option<i32>.some(v)` 与 `some(v)` 等价 |
| `TryBindMatchParity` | `if (let v := a.some)` 与双臂 match 输出 byte-exact 一致 |

负例（`ExpectedExitCode: 1`，无 Run 段）：

| 用例 | 验证点 |
|---|---|
| `MatchNotExhaustive` | 缺臂报 E_MATCH_NOT_EXHAUSTIVE（含缺失变体名） |
| `MatchUnreachableArm` | 被遮蔽臂 / 重复字面量 |
| `MatchBadPattern` | 字面量臂用于 enum、or 成员带载荷、`_` 作绑定名、接口 scrutinee |

## 7. 风险与缓解

| # | 风险 | 缓解 |
|---|---|---|
| 1 | 短名解析时机（最大技术风险，已在 §0 化解） | 绑定期重写；`MatchValuePayloadCopies`/`MatchFullAndShortPath` 专项覆盖 |
| 2 | BP 双入口（AddExpression / ResolveExpressionType）重复重写 | MatchExpression 节点 memoize 字段，单次构造 |
| 3 | 合成节点 ScopeId 陷阱（BP 历史教训） | 优先 FromString 合成；必须手工 new 时显式 MintChildScope；`MatchGuardSeesBinding` 验证作用域 |
| 4 | EP `=>` 词法最长匹配 | 插入点固定在单 `=`(L665) 之前；Lexer 单测跑 `x =>`/`x ==`/`x =` 三态 |
| 5 | EP char 字面量 token 是否存在未核实 | V1 字面量臂先支持 i64/string/bool（两侧已稳）；char 臂在阶段 2 开始时核实 `Lexer.penguin` 后决定：有则直接支持，无则本批不做（设计文档 char 属跟随项） |
| 6 | 保留字冲突 | 已 grep：BabyPenguin/Examples/Tests 的 .penguin 代码块零命中（仅注释/C# 局部变量），关键字化安全；EP 侧 `starts_any_keyword` 已覆盖 `m` |
| 7 | bootstrap 时长 | 阶段 2 用 pass1 快速环（零 bootstrap）；阶段 3 一次性全链；测试日志全部 tee 落盘，避免重跑 |
| 8 | 两侧语义漂移 | 全部用例 byte-exact 双编译器断言 + `--probe` 对拍 + `TryBindMatchParity` |
| 9 | `mut v` 载荷绑定的 mut 语义两侧不一致 | BP 侧合成 `let mut`（AddVariableSymbol 的 Mutability）；EP 侧 mk let-mut 节点；`MatchValuePayloadCopies` 双侧断言 |

## 8. 里程碑与提交（分支 `feature/match-expression`）

| 提交 | 内容 | 门禁 |
|---|---|---|
| m1 | BP：g4 + SyntaxNodes + ErrorCode（解析层，尚无语义） | `dotnet build`；语法冒烟（match 能 parse，未绑定期报 E_UNSUPPORTED 占位可接受则先跳过） |
| m2 | BP：MatchRewriter + ICodeContainer 挂接 + 穷尽性检查 | §2.4 三条命令全绿 |
| m3 | EP：Token/Lexer/Parser/AST/Formatter + ErrorCode | pass1 可编译含 match 的用户程序（手工样例） |
| m4 | EP：SemanticBindExprMatch + 源集注册 + MatchTest 扩列 | §3.4 命令全绿（babypenguin + pass1） |
| m5 | bootstrap + 全矩阵 + Apply To 终态 | §4 命令全绿，无新红 |
| m6 | 文档双树 + README | `make docs-site` 构建通过 |
| m7（可选） | stdlib 示范改写 | MatchTest + json/queue 相关既有测试全绿 |

每个里程碑一次 commit（AGENTS.md 工作流）；m5 前不合回 master。
