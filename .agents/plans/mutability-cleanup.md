# 可变性清理与数组默认修复计划

日期：2026-11-16
分支：`feature/mutability-cleanup`（建议）
状态：计划已批准范围——保留字段 mut 功能本身，清理库/编译器中不正确、不必要的使用；修复数组默认可变问题。

## 设计决定（已定，不再讨论）

1. **字段 mut 功能保留**——语言规则不动，它是内部可变性（C++ `mutable` / Rust `Cell` 的字段形态）的正规通道。
2. **`mut` 值类型参数 = C++ 按值传递**，修改不外泄是预期行为，不加 lint、不改语义。
3. `display_name()` 的 mut 前缀可读性问题**暂不处理**。
4. 数组读魔法方法吃 `mut` 参数 + 默认可变的问题**纳入本计划修复**（项 B）。

## 项 B：数组默认可变性修复（先做，A 依赖它的底层松动）

### 问题

- EP `core_builtin.penguin:1327-1350`：读操作 `__array_at` / `__array_size` / `__array_iter` 的参数是 `a : mut array<T>`（读不修改数组，却要求可变视图）；
- 底层 extern 同病：`__array_len` / `__array_get`（读）吃 `mut array<T>`，`__array_copy_range` 的只读源 `src` 也吃 `mut`；
- BP `Builtin.penguin:674-698` 镜像同样：`at` / `size` / `iter` 吃 `mut array<T>`；
- BP `ArrayType.cs:68`：拼写不带可变性前缀时 `Auto` **折叠成 Mutable**；`SemanticModel.cs:617-625` 语义层同款特设——数组因此成为全语言唯一"默认可变"的类型，理由是实现压力（魔法方法吃 mut 接收者）而非语义。

### 修改清单

**EP `EmperorPenguin/std/penguin/core_builtin.penguin`**：

| 函数 | 现签名 | 新签名 | 说明 |
|---|---|---|---|
| `__array_len` | `a: mut array<T>` | `a: array<T>` | 读 |
| `__array_get` | `a: mut array<T>` | `a: array<T>` | 读；`ArrayIterator.next` 经 immut 引用调用 |
| `__array_copy_range` | `dst: mut, src: mut` | `dst: mut array<T>, src: array<T>` | 只读源 |
| `__array_at` | `a: mut array<T>` | `a: array<T>` | 魔法读 |
| `__array_size` | `a: mut array<T>` | `a: array<T>` | 魔法读 |
| `__array_iter` | `a: mut array<T>` | `a: array<T>` | 魔法读；返回 `mut ArrayIterator<T>` **保持**（迭代器游标可变是预期行为） |
| `ArrayIterator.array` 字段 | `mut array<T>` | `array<T>` | immut 引用 + `current: mut u64` 游标 |
| `__array_new` / `__array_set` / `__array_set_checked` / `__array_fill` | mut | **不变** | 写路径与构造保持 mut |

**BP 镜像 `BabyPenguin/Builtin.penguin`**（必须双侧同步，Builtin 镜像陷阱）：

- `at(a: mut array<T>)` / `size(a: mut)` / `iter(a: mut)` → 参数改 `array<T>`；
- `set` / `set_checked`（若有）保持 `mut array<T>`；
- `ArrayIterator` 字段 `array: mut array<T>` → `array<T>`（642 行附近）；
- `create(len, fill) -> mut array<T>` 返回 mut **保持**（mut 绑定直接接；immut 绑定走 mut→immut 初始化下降，合法）。

**BP C# 侧**：

- `ArrayType.cs:68`：`Auto → Mutable` 折叠改为 Immutable（与其他类型一致）；
- `SemanticModel.cs:617-625`：数组 Auto→Mutable 特设退役（删除或改注释说明默认 immutable）；
- 执行时定位魔法方法绑定层若存在"接收者可变性预检查"（`a.at` 绑定时要求 a 为 mut 的逻辑），同步放宽为按新签名检查。

### 安全性论证（已验证）

- mut→immut 传参方向合法：mut 数组调 immut 读方法无损；
- immut 数组调 `set`：immut 实参传 mut 参数 → 类型检查拒绝，**正是期望的防线**；
- 全库裸 `array<T>` 拼写（不带 mut/!mut）仅 5 处且全在注释/报错文案——**默认翻转零迁移**；
- stdlib 全部显式 `mut array<T>` 声明（vector.buf 等）不受影响。

### 文档与测试

- `docs/zh/specifications/03_DataTypes.md` + `docs/en/.../03_DataTypes.md` 数组节："裸 `array<T>` 默认可变" → **默认不可变**，`mut array<T>` 才可写（双侧同步改）；
- 新增 `Tests/ArrayTest/`：
  - immut 数组 `at`/`size`/for-in 可用（绿）；
  - immut 数组 `set` 编译错误（负测试：ExpectedExitCode 非 0）；
  - mut 数组全套照旧（防回归）；
  - 嵌套 `array<array<T>>` 照旧。

### 验证

1. `dotnet run --project Tests/PenguinTestRunner.csproj -- --compilers babypenguin`（快循环）
2. `dotnet test`（BP 内部单测）
3. `make bootstrap` + `make test`（全矩阵）

### 连锁收益（A 批 2 一起做）

`_VectorIterator` 构造参数 immut 化后，`Vector.iter(this)`（immut 接收者）喂 `this.buf` 不再要求 buf 为 mut → `Vector.buf/len/cap` 可降 Auto（写路径全在 mut-this 方法里）。hashmap 的三个存储 Vector 同理评估。

## 项 A：字段 mut 使用清理（B 之后，分四批）

### 规模

mut 字段声明全库约 **1198 处**：std+utils 211（scheduler 系 130、hashmap 17、core_builtin 12、dynlib 26…），src 987（AST 271、LLVMEmitter 105、SemanticModel 91、BoundDefinition 70、IncrementalSession 47…）。

### 分类标准（每个 mut 字段问"谁写它"）

| 类别 | 判据 | 处置 |
|---|---|---|
| **1 不必要** | 写路径全部在 `mut this` 方法或构造器里 | 字段降 Auto（跟随对象） |
| **2 不正确** | immut-this 方法写它，但语义是逻辑状态变更，且全调用链持有 mut 视图 | 方法改 `mut this` |
| **3 正确保留** | 真内部可变性（memoize/缓存/惰性初始化/共享统计），调用方持 immut 视图也要更新 | 保留 mut 声明 + 字段旁补注释 `// interior: <reason>` |

### 已知实例与处置

| 实例 | 类别 | 处置 |
|---|---|---|
| `utils.penguin` StrMap.set（immut this 写 4 个 mut 字段，utils.penguin:244） | 2 | 改 `mut this`。已验证全库无 immut StrMap 视图调用点，预期直接编译过 |
| `LLVMEmitter.fcl_memo` / `fel_memo`（mut StrMap 字段） | 3 | 保留——谓词 immut this 经 `emitter: mut Option` → `fcl_memo: mut` 的 mut 字段链 memoize，正统模式，补注释 |
| `LLVMTypes.emitter: mut Option<LLVMEmitter>` | 3 | 保留——immut 协作者身上的可变回链，补注释 |
| `Vector.buf/len/cap` | 1（B 之后） | 降 Auto |
| hashmap `occupied/keys/values` | 待审（B 后同 Vector） | 批 2 |
| scheduler / scheduler_mt / scheduler_free（130 处） | 待审 | 跨协程共享状态，预计大量类别 3——单独一批谨慎处理 |
| AST.penguin（271 处） | 待审 | parent/back-ref 预计类别 3；载荷字段预计类别 1 |

### 审计方法（每批）

1. 列出目标文件所有 mut 字段 + 所有 immut-this 方法；
2. 对每个 mut 字段找全部写点，按分类标准归类；
3. 类别 2 改动前先确认调用链可变性（grep 调用点的持有方式）；
4. 类别 3 必须补 `// interior: <reason>` 注释，无注释的类别 3 视为待审。

### 分批（风险从低到高，每批一个 commit，全绿才进下一批）

- **批 1（M2）**：`src/utils.penguin` —— StrMap.set 改 mut this；List/Queue 字段审视。工具层、被全库依赖、改动小验证快。
- **批 2（M3）**：std 容器（vector/hashmap/json/io/core_builtin）——含 B 的连锁降级（Vector.buf 等）。
- **批 3（M4）**：src/llvm + src/bound 的 memoize/registry 字段（LLVMEmitter/SemanticModel/GlobalIndex/IncrementalSession）——只动明确类别 2 的，类别 3 补注释。改的是编译器自身源码，**必须 `make bootstrap` 全链验证**。
- **批 4（M5）**：AST.penguin + scheduler 系（最大最敏感）——单独一轮。

### 每批验证

- 快循环：`dotnet run --project Tests/PenguinTestRunner.csproj -- --compilers babypenguin`
- 批 2+：`make bootstrap`（EP 自举——编译器要重新编译自己）
- 全矩阵：`make test`
- 类别 2 的每个改动配一个 md 回归测试（锁"写需 mut 视图、读经 immut 视图"的语义）

## 里程碑与提交

| 里程碑 | 内容 | 验证门槛 |
|---|---|---|
| M1 ✅（2026-11-17 完成，验收通过） | 项 B 全部（EP+BP+Builtin.penguin 镜像+文档+测试） | BP 快循环 477/477 + BP 单测 83 + EP.Tests 473 + bootstrap 收敛 + 全矩阵 2034/0/0 |
| M2 ✅（2026-11-17 完成，验收通过） | 批 1（utils） | BP 快循环 477/477 + bootstrap 收敛 + 全矩阵 2034/0/0 |
| M3 ✅（2026-11-17 完成，待验收） | 批 2（std 容器 + B 连锁降级） | BP 快循环 477/477 + bootstrap 收敛 + 全矩阵 2038/0/0（基线 2034 + 新负测试 StrMapImmutableSetRejected ×4 编译器） |
| M4 ✅（2026-11-17 完成，待验收） | 批 3（EP src bound+llvm+meta+project+dynlib + ast 的 Token；约 665 字段审计：108 降 Auto、~555 归③注释、2 死字段不动、类别② 0 例） | BP 快循环 478/478 + bootstrap 收敛（exe 0778a14b/lib e3908fae）+ 全矩阵 2038/0/0 |
| M5 ✅（2026-11-17 完成，待验收） | 批 4（AST.penguin 271 处：233 降 Auto、38 归③、②0 例；scheduler 三件套 130 处：**零降级**、全③分组注释；写点改造 122 处——96 构造局部 mut 化 + 18 链赋值改"填完再包" + set_def_source_file 20 分支 + 2 处 mut 绑定/for-in 重绑定） | BP 快循环 478/478 + pass1 发射绿 + bootstrap 收敛（exe 0778a14b 与 M4 逐字节一致 / lib 7a80ae06 随源更新、pass4=pass5）+ 全矩阵 2038/0/0；scheduler 零降级 → gc-bench 按计划豁免 |

## 风险与回退

- **已记录（M1 验收遗留）**：
  1. 派生引用写语义 BP/EP 分叉：BP 按接收者类型拒绝（immut 类型一律拒 set），EP 按 binding 放行非 identifier 接收者——`grid.at(0).some.set(...)` 在 EP 仍编译通过。跨编译器统一留待后续轮（可并入 M4 或独立 issue）。
  2. 新增 ArrayTest 四例 Apply To 暂为 BabyPenguin；bootstrap 收敛与全矩阵绿已旁证 EP 兼容，后续可用 `--probe` 扩 Apply To 到 pass2/pass3。
  3. **M2 遗留（M3 已处理一半）**：`BabyPenguin/Utils.penguin` 的 StrMap.set/rehash 已改 `mut this`（语义与 EP 对齐，负测试 StrMapImmutableSetRejected 锁定）；但**字段降级在 BP 侧回退**——见 M3 遗留 1。
  4. **M2 遗留**：`iter_mut(this) -> mut _ListIterator<T>` 返回 mut 迭代器但迭代器持 immut List、元素实际不可写——名不副实，动公共签名超出清理范围，留主人决定（可并入接口轮讨论）。

- **已记录（M4 执行遗留）**：
  1. **BP 读视图缺口的精确边界（M4 实验实锤，M3 遗留 1 的细化）**：BP 一级成员访问（`o.method()`，prefix 是简单绑定名）经 ResolveSymbolUncached 有 Auto 跟随；**二级链**（`this.f.m()` / `x.f.push(...)`，MemberAccessExpression 树）经 `ResolveMemberAccessExpressionSymbol` 用 `ownerType.FullName()` 拼名，**丢失**基座可变性 → immut 视图 → mut-this 方法调用 E_TYPE_MISMATCH。**赋值路径**（语句级 `a.b.c = v` 的 memberChain）逐级跟随（实验 `h.mid.inner.flag = true` 编译且生效）。**参数检查**：BP convertParams 只比 TypeNode 名不比可变性（immut 实参传 mut 参数静默放行）；EP 严格。**推论**：EP src 字段降 Auto 的安全条件 = 写点全为「mut-this 方法/构造器/mut 局部的一级赋值（含三级链赋值）」且读链无 mut-this 方法调用（intrinsic/数组 magic/immut-this 方法均可）。本批所有降级均按此判据；被读链 push 卡住的一律③。
  2. **BP 程序入口是 initial 块**：顶层 `fun main()` 在 BP 下不被执行（探针无输出虚惊一场）——写 BP 行为探针时必须用 initial 块。
  3. **pass1 的 BP 编译输入只有 `--` 前的项目文件**：`--` 后参数是编译产物的运行参数（EP in-process 编译下一轮）；EP utils.penguin 不在 Pass1 项目 sources 里——BP 编 pass1 用的 `_utils.List/StrMap` 是 **BP 自动加载的 BP 版**（extern + 字段全 mut）。BP 快循环不编译 EP src（BabyPenguin 忽略 Compile.Args）；EP src 改动的最快 BP 侧验证是 pass1 发射命令（本批每文件组跑一次）。
  4. **类别② 0 例**：EP src 的 immut-this 写 mut 字段全是正统 interior（协作者回链/memoize/enum-payload 回填），无 M2 StrMap 型"逻辑状态变更"案例——没有方法需要改 mut this。
  5. **死字段**：`BoundMetaFunctionDefinition.native_ptr/is_compiled` 全库无读写点——未动（死字段清理独立做）。
  6. **BP 版 Utils.penguin 的镜像同步**：本批未动 BabyPenguin 侧任何文件（M3 遗留 1 保持原状——BP 版 StrMap 字段仍全 mut）。

- **已记录（M3 验收遗留）**：
  1. **BP 读取路径无"Auto 字段视图跟随接收者"**：BP binder 把成员读取解析为声明折叠后的 immutable 视图（ICodeContainer `ResolveMemberAccessExpressionSymbol` 用 `ownerType.FullName()` 拼名解析、丢失基座可变性；赋值路径 362-374 行有跟随但读取路径 `return symbol.TypeInfo` 没有）。后果：BP 侧 `BabyPenguin/Utils.penguin` StrMap 六个字段无法降 Auto（`this.heads.push` 在 mut-this 方法里也会 receiver 检查失败）；EP 版 utils 的 Auto 字段能过纯粹因为 `__array_*` 是 binder 按名识别的 intrinsic、无参数可变性检查。修复需动 BP 表达式类型推断核心，且牵连遗留 1（派生引用写 BP/EP 分叉——enum payload 的 Auto 成员视图一旦跟随基座，BP 的"按接收者类型拒绝"行为会变），**留待派生引用写统一轮一起做**。
  2. **迭代器游标一律保留 mut**（M3 执行决定，跟随 M1 的 ArrayIterator.current 先例）：`_VectorIterator.cursor`、HashMap 三迭代器 `cursor`、`RangeIterator.current`、`StringSplitIterator.pos/done`、`StringLineIterator.pos`、BP `ListIterator.current` 均保留 + `// interior:` 注释。理由：next() 经 IIterator vtable 派发的接收者视图约定未审（接口轮话题）。EP for-in 解糖把 `__iter` 声明为 mut 绑定（SemanticBindBodies.penguin:1336），理论可降，但翻 M1 已验收决定的风险不对称——收益纯声明清理。
  3. **`KeyValuePair.key/value` 保留 mut**（hashmap.penguin）：注释明说是有意的公共可变数据载体（与 `__builtin.Pair` 不可变字段区分的存在理由），消费者持 mut 视图可写——属 API 设计而非误用。
  4. `HashMap.iter/iter_mut(mut this)` 接收者比 EP Vector 的 `iter(this)` 严（读操作却要求 mut 视图）——immut→mut 方向的方法放宽不在本批三分类处置里（三分类只处理 mut 字段与 immut-this 写），留接口轮统一审视迭代入口签名。

- **已记录（M5 执行遗留）**：
  1. **EP enum-payload 视图链赋值限制（新实锤，M4 遗留 1 的 EP 侧补充）**：EP 自举检查拒绝「经 enum payload 视图写 Auto 字段」（`e.node.f = v`，即使 e 是 mut 绑定）；BP 对 mut 绑定的同款链赋值放行。双编译器交集下 Auto 字段的合法写形态只剩「mut 绑定类实例上的一级赋值」——AST 合成代码应一律「先填类实例、再包 enum」（M5 在 SemanticBindBodies for-in 解糖改了 5 块作范本）。统一时机：可与派生引用写统一轮合并。
  2. `FunctionCallExpression.arguments` 是 AST 里唯一非 List 的③字段（`fc.arguments.push(...)` 读链）——BP 读视图缺口修复后可随 37 个 List 字段一起降。
  3. `_TimerWait.finished`（三调度器各 1 处）全库无写点——疑似 BP parity 占位/死字段，随死字段清理轮（native_ptr/is_compiled 同批）处理。
  4. **scheduler 零降级决策**：`_ChanNode/_ChanQueue/_ChanList` 技术上满足 M2 判据（注释已注明 "technically Auto-eligible"）——若未来某轮决定降级，须三实现同步改 + 跑 gc-bench。
  5. **AST 构造局部风格**：96 处「构造后回填」局部统一 `: mut` 接法——新代码约定：new 出来还要填字段的对象一律 mut 绑定（写进收尾总结的约定节）。

- **BP 绑定层未知点**（M1）：魔法方法绑定若硬编码了接收者 mut 检查需同步放宽——执行时以测试红点定位；

- **类别 2 撞隐藏调用点**（A 各批）：immut 视图调用点可能漏 grep——bootstrap 双实现（BP 编 EP、EP 自举）互为交叉验证；
- **scheduler 批**：涉及 mt-scheduler 共享状态语义，改动前逐字段确认是否 stealability/Shareable 判定依赖（对照 `.agents/plans` 调度器决议）；
- 回退单位 = 每批一个 commit，revert 粒度清晰。

## M5 执行记录（批 4，2026-11-17）

范围：`EmperorPenguin/src/ast/AST.penguin`（271 处 mut 字段）+ `std/penguin/scheduler{,_free,_mt}.penguin`（130 处）。工作区 15 文件，+601/-382。

**前置探针实验（M4 遗留 1 的再细化，双编译器行为分叉新证据）**：
- BP：immut 绑定基座（含 immut enum 绑定 + payload 链赋值 `e.node.f = v`）写 Auto 字段 → E_MUTABILITY 拒绝；**mut** enum 绑定 + payload 链赋值 → 放行。
- EP（自举第二阶段检查）：**经 enum payload 视图写 Auto 字段一律拒绝（即使外层是 mut 绑定）**——M5 首次实锤（18 个 "Cannot assign to field 'base_expr'…"，无 BP 对应错误）。
- 双编译器交集判据（M5 版）：Auto 字段的可写形态 = **mut 绑定类实例上的一级赋值**（构造后回填的 enum 包装应"先填类实例再包 enum"）。

**AST.penguin 处置（①233 / ②0 / ③38）**：
- ① 233 处降 Auto：全部标量/Option/SourceLocation/enum 标量字段（location×48、name 系、is_* 布尔系、Option 子树系、bound_class_name、slot、operator_value、pattern、arguments 试降后见下）。写点全为 Parser/合成路径 mut 局部（构造后回填）一级赋值；build_text() 读链全 immut（标量读 + immut-this 方法）。
- ③ 38 处保留 mut：37 个 `_utils.List` 字段（全库 215 处 `x.f.push()` 二级读链 mut-this 调用——BP 读视图缺口，M3 leftover 1）+ `FunctionCallExpression.arguments`（`fc.arguments.push(...)` 同款读链；文件头统一注释 + 字段级注释）。
- 类② 0 例（M4 结论延续：无 immut-this 逻辑写）。
- 配套写点改造（AST 降级的前提，共 122 处）：
  1. 96 处「`let x: AstClass = new AstClass(...)` 构造后回填」的 immut 标注局部统一改 `: mut`（Parser 48、MetaEngine 6、Coroutine 15、Generator 9、Lambda 3、Expressions 4、Bodies 若干等）——构造即回填的对象一律 mut 绑定；
  2. SemanticBindBodies for-in 解糖 5 个块（18 处链赋值）改「先填类实例、再包 enum」（iter_ma/next_ma/isnone_ma/some_ma/assign_stmt）——同时满足 BP 与 EP；
  3. `set_def_source_file`（SemanticShared）20 个 enum-payload 分支改「payload 读到 mut 局部再写」（is_exported 同款先例模式）；
  4. SemanticBuildScopes for-in 循环变量上的 `func.function_def.name = ...`（primitive-for 临时重命名探测）改 mut 局部重绑定；
  5. SemanticBindExprCoroutine `cast_ts`（spawn_type_spec 返回值回填 is_mutable）改 `: mut` 接法（Lambda/Generator 已有先例）。
- 验证方法：批量降级 → pass1 发射（BP 编 EP src + EP 内部检查双阶段）→ 红点精确定位 → 回退/改写点 → 迭代 11 轮全绿。回退仅 1 处（arguments）。

**scheduler 三件套处置（①0 / ②0 / ③130，零降级）**：
- 决策：全部归③ + 每字段组归类注释（scheduler 22 处、free 23 处、mt 23 处 interior: 注释 + 三个文件头 M5 总注）。理由：(a) 字段是跨协程（classic/free）跨线程（mt/free 的 AsyncQueue/registry）共享状态——投递侧经 mut 视图写、挂起等待方经 immut 接口视图（IFuture.poll/ISource.current/IChannel.is_closed）读最新值，正是③的定义；(b) 容器/锁字段的读链全是 `this.f.push/enqueue/swap` 二级 mut-this 调用，BP 读视图缺口卡死；(c) `_ChanNode/_ChanQueue/_ChanList` 与 M2 已降级的 utils 容器完全同构（技术上可降，注释已注明），但作为跨调度器共享状态保持三实现一致；(d) 全局变量（时钟/队列/registry/组件锁）是调度器状态机本体。
- 迁移前确认：stealability/Shareable 分析（Pass 10）读类型不读字段可变性；可变性声明无运行时语义（纯编译期检查）——降级与否不影响并发行为，纯注释改动零风险。
- gc-bench 豁免理由：零实际降级（纯注释），协程运行时行为路径无任何变化；全矩阵调度器行为测试（AsyncTest/ConcurrencyTest 系）全绿已旁证。

**验证**：BP 快循环 478/478；pass1 发射绿（11 轮迭代后）；`make bootstrap` 收敛（exe 0778a14b 与 M4 逐字节一致——main.penguin 未动；lib 7a80ae06 随编译器源更新，pass4=pass5 互证）；`make test` 全矩阵 2038/0/0（SKIP 231 与基线一致）。



## M4 执行记录（批 3，2026-11-17）

范围：EP src/bound + src/llvm + src/meta + src/project + std/penguin/dynlib.penguin + src/ast/{Token,SourceLocation,Formatter}（AST.penguin 本体与 scheduler 系留 M5；src/ir 不在本批）。61 文件，+495/-141 行，114 行归类注释。

**处置统计（①降 Auto / ②改方法 / ③注释保留 / 不动）**：

| 文件（组） | ①降级 | ③保留 | 备注 |
|---|---|---|---|
| BoundStatement/Expression/Symbol/Type/Scope/CompilationUnit/Registry | 48 | 27 | ③=full_name/enclosing_scope/parameters（enum-payload 回填+push 链）、generic_args、registry List、memo 索引 |
| LLVMData | 20 | 8 | ③=method_ptrs/fields/variants/interface_vtables（push 链）、payload_bound_type/StringLitEntry.id（**immut 绑定写**）、param_types |
| EmitPlan | 34 | 2 | ①含全部 needs_*/has_* 布尔（三级链赋值 `em.plan.x = true` 实验证明 BP 逐级跟随）+ 10 镜像表；③=emitter 回链/emit_order |
| LLVMEmitter + 9 协作者回链 + LLVMCompiler | 1 | 115 | Emitter 全③（immut 协作者经回链 push/append/set）；Compiler.verbose ① |
| SemanticModel + pass 协作者（model×14/owner×13 回链） | 17 | ~150 | Model/Monomorphize/Concurrency/TypeInterner/BindExpressions/IncSession/GlobalIndex/MetaEngine/dynlib/DynlibStub/Project/EPCompiler 类头③；Shared/MatchNameShape/MetaSeedFp/VCF.cursor ① |
| BoundDefinition | 9 | 61 | ①=array_intrinsic/is_value_class/is_funval/enclosing_ns/location×5；③=pass_index×16（set_pass_index enum-payload 写）、全部 List、ast_source（session_swap_ast enum-payload 写，**降级被 pass1 红点拦下回退**）、native_ptr/is_compiled（死字段不动） |
| CompilerConfig + Token | 5 | 8 | Config 标量①/option List③；TokenStream.pos ③（immut-this advance 自增游标） |

合计：**① 108 处降 Auto；② 0 例；③ ~555 处注释保留（类头或字段级）；不动 2（死字段）**。

**验证**：pass1 发射（BP 编 EP src，每文件组）全绿；BP 快循环 478/478；`make bootstrap` 收敛；`make test` 全矩阵 **2038/0/0**（SKIP 231 为常规组合跳过，与基线一致）。

## 明确不做（本轮）

- 语言规则收紧（mut 字段整体替换的限制等）——等清理完成后再评估是否还有必要；
- `display_name` 前缀、值类型 mut 参数 lint、别名引用/inout——独立话题。

## 收尾总结（M5 完成，五批全部收口，2026-11-17）

### 合计统计

| 批 | 范围 | ①降 Auto | ②改方法 | ③注释保留 | 新增测试 | 验证 |
|---|---|---|---|---|---|---|
| M1 | 数组默认 immut（EP+BP 签名/C# 折叠/文档） | 1（ArrayIterator.array 等） | 0 | — | ArrayTest ×4 | 477/477 + 单测 + bootstrap + 2034/0/0 |
| M2 | utils.penguin | 14（git 净） | **StrMap.set/rehash 改 mut this**（唯一②案例） | 2 处注释 | 0 | 477/477 + bootstrap + 2034/0/0 |
| M3 | std 容器 + B 连锁 | 28（git 净） | 0（BP 镜像同步 M2 的 set/rehash） | 10 处（游标×6 先例 + KeyValuePair 等） | StrMapImmutableSetRejected ×4 | 477/477 + bootstrap + 2038/0/0 |
| M4 | EP src bound+llvm+meta+project+dynlib+ast/Token（~665 字段） | 134（git 净；记录口径 108） | 0 | 66 处注释（覆盖 ~555 字段） | 0 | 478/478 + bootstrap + 2038/0/0 |
| M5 | AST.penguin + scheduler 三件套 | 233（全部 AST） | 0 | 68 处注释（AST 38 字段 + scheduler 130 字段=168 字段） | WaitTickExplicitUnit 红哨兵 ×2 | 478/478 + bootstrap + 2038/0/0 |
| **合计** | | **净 -410** | 1 案例（2 方法×2 实现） | **134 处 interior: 注释**（覆盖约 750+ 字段/全局） | 6 例 | |

### 全库 mut 字段声明对比（EP src+std 口径：`^\s+\w+: mut ` 类字段）

- **改前（M1 前，a0559807）：1183 处** → **改后（M5 工作区）：773 处**（净 -410，-34.7%）
- 剩余 773 处全部为已审计③（有 interior:/组级归类注释）：LLVMEmitter 105、SemanticModel 91、BoundDefinition 61、scheduler_free 47、IncrementalSession 47、scheduler_mt 45、scheduler 38、AST 38（List+arguments）、GlobalIndex 35、dynlib 26、其余散布于 bound 协作者回链/memoize/registry。
- BabyPenguin 镜像侧（Builtin.penguin/Utils.penguin）除 M1 签名同步外字段未降（BP 读视图缺口，见遗留 1）。

### 五批形成的新约定

1. **构造即回填的对象一律 `let x: mut T = new T(...)`**（M5，96 处统一）——immut 标注构造再回填是写点陷阱。
2. **AST 合成「先填类实例、再包 enum」**（M5）——经 enum payload 视图写 Auto 字段 EP 一律拒绝。
3. **跨协程/跨线程共享状态 = 正统 interior**（scheduler 全③先例）——投递侧 mut 视图写 + immut 接口视图读是③的标准形态之一。
4. 迭代器游标一律保留 mut（M3 先例，M5 _ChanListIterator 跟随）。

### 遗留问题清单（供后续轮次决策）

1. **BP 读视图缺口 + EP enum-payload 链赋值限制（本计划最大遗留，建议独立一轮统一修）**：BP binder 成员读取不跟随接收者（M3 遗留 1、M4 实验细化一级/二级/赋值路径边界、M5 再实锤 EP 侧经 payload 视图写 Auto 一律拒绝）。修复后可解锁：AST 的 37 List 字段 + arguments、utils BP 版 StrMap 六字段、BoundDefinition ast_source 等。牵连派生引用写统一（M1 遗留 1）。
2. **派生引用写语义 BP/EP 分叉**（M1 遗留 1）：`grid.at(0).some.set(...)` EP 仍放行。
3. **`wait N tick` 双侧破损**（M5 哨兵 Tests/TimingTest/WaitTickExplicitUnit.md，已知红 ×2）：EP Parser 从不消费 Tick token/is_tick_unit；BP 语法无该 arm。测试文件注明根因位置。
4. **iter_mut 名不副实**（M2 遗留 4）+ **HashMap.iter/iter_mut(mut this) 过严**（M3 遗留 4）+ **迭代器游标 vtable 接收者约定未审**（M3 遗留 2）——接口轮统一。
5. **死字段清理**：BoundMetaFunctionDefinition.native_ptr/is_compiled（M4）+ _TimerWait.finished ×3 调度器（M5，无写点）。
6. ArrayTest 四例 Apply To 扩展 pass2/pass3（M1 遗留 2，--probe 即可）。
7. `display_name` 前缀可读性、mut 值参 lint、语言规则收紧评估（计划「明确不做」节，独立话题）。

---

## 后续轮次（2026-11-23 启动；协调者分派 + 验收，计划文档由协调者维护）

依据：上面「遗留问题清单」第 1–6 条。第 7 条按主人 2026-11-16 的决定不做。

### F1 · tick 长写法收尾 + 死字段 + 测试扩面（✅ 2026-11-24 完成，协调者验收通过）

**纠正（重要）**：`wait <n> tick;` **不是坏掉的功能，而是调度器设计 M0（2026-09-29 决议）刻意删除的语法**——`docs/zh/wip/concurrent_scheduler.md`：「两个已删除的写法（M0 已落地）：`wait n tick;`（带 `tick` 的长写法——语法产生式已删，只留 `wait n;`）」。M5 加的哨兵 `Tests/TimingTest/WaitTickExplicitUnit.md` 断言「应该能运行」，**方向错误**（M5 验收时未对照调度器决议，协调者责任）。本批把它改正。

实际存在的问题（已核实）：

1. **EP 静默接受已删除的语法并输出坏 IR**：解析器 wait 分支（`Parser.penguin` ~800-810）只读操作数、不看后面；`tick` 在 EP 词法里是关键字（`Lexer.penguin` ~150），于是 `wait 10 tick;` 被解析成 `wait 10` + 一个变成「空表达式」的多余关键字。发射器 exit 0，写出畸形 IR（`add i64 0, ` 操作数为空），到 clang 链接才失败（记录：`build/testruns/20261117-073142/pass3/TimingTest/WaitTickExplicitUnit/compile.log`）。
2. **`tick` 关键字两侧分叉**：EP 保留它，BP 不保留——用 `tick` 当变量名的程序在 BP 能编、在 EP 出错。
3. **两侧残留半截支持代码**：EP `WaitExpression.is_tick_unit`（AST + `build_text` 分支）、`MetaEngine.penguin:1583`、`SemanticBindExprCoroutine.penguin:333` 绑定分支；BP `WaitExpression.IsTickUnit`（`WaitExpression.cs:15,30,59`）、`06_SyntaxRewriting.cs:396-407` 改写分支及过时注释「`wait n;` == `wait n tick;`」。

目标行为：

- A. `wait <expr> tick;` 在每个编译器上都是**编译错误**，报错说明这是已删除的长写法并提示改写 `wait n;`。
- B. `tick` 在两侧都是普通标识符（EP 不再保留该关键字）。
- C. 两侧不再有 tick 的死代码。

同批处理：

- **死字段**：`BoundMetaFunctionDefinition.native_ptr/is_compiled`（`BoundDefinition.penguin:414-415`，读写皆死）；`_TimerWait.finished`（三个 EP 调度器各一处，EP 内零读写）。已核实 C 运行时不依赖 `_TimerWait` 布局——`std/c/scheduler.c` 用自己的 `MtTimer` 结构，`_emperor_mt_timer_at(int64_t deadline)` 按值接收截止时间。
- **测试扩面**：M1–M5 新增的 ArrayTest 四例用 `--probe` 跑 pass2/pass3，绿则扩 Apply To。

**F1 执行记录（2026-11-24）**：

- 派发两次：第一次启动后不久失联、零进度；重新派发并加上「每步写进度文件」的纪律后完成。
- 验证：BP 快循环 480 通过 / 0 失败 / 0 错误（SKIP 1）；BP 单测 83/83；pass1 发射；bootstrap 收敛；全矩阵 PASS 2048 / FAIL 0 / ERROR 0 / SKIP 235（共 2283）。EP 对 `wait 10 tick;` 实跑：exit 1、恰一条 E_PARSE、无产物；`tick` 作标识符两侧通过。
- 测试扩面：`ImmutableArraySetRejected`、`MutableArrayStillWorks` 加了 Pass2/Pass3。`ImmutableArrayRead`、`NestedArrayDefaultImmutable` 在 EP 上红——根因是 EP 的数组元素类型漏洞（见 F2 实测矩阵 #9），与 M1 的改动无关。
- **M5 回归（本批还债）**：`dotnet test EmperorPenguin.Tests` 在 HEAD c79b912d 上是 393 通过 / 80 失败，全部是 `ASTBuildTextTest`——M5 把 AST 字段降成跟随接收者之后，这个测试类仍用不可变绑定从外部写字段（`Cant assign to immutable symbol 'emperor.ConstantExpression.value'`）。M2–M5 的验收清单漏了 EP 单测（只有 M1 跑过），所以一直没被发现。施工队用 `git archive HEAD` 导出干净副本实跑确认与 F1 无关，并受命在本批修复（只改测试代码：274 处构造改成 `let x : mut emperor.X = ...`，不动期望输出），协调者单独提交。
- **流程规则（即日起对所有里程碑生效）**：每个里程碑的验收必须同时包含 `dotnet test BabyPenguin.Tests` 与 `dotnet test EmperorPenguin.Tests`（各自加 `-m:1`），缺一不可。
- 顺带落盘的两个停放复现（`## Skip`；框架文档明确支持把已知红哨兵停成 SKIP）：`Tests/BasicTest/CallNonFunctionLocalCrash.md`（BP 把非函数当函数调用会崩溃退出 134，EP 报的是内部错误码 E_INTERNAL）、`Tests/BasicTest/StrayTokenAfterLetInitializer.md`（EP 的 `TokenStream.expect` 不匹配时只往 stdout 打印、不登记错误，多余记号被静默接受；BP 正确拒绝）。两者都是存量问题，留待后续修复。
- **协调者验收（2026-11-24，通过）**：独立探针确认 `wait 10 tick;` 与 `let v : i64 = wait 10 tick;` 在 BP（exit 1 + 提示语）和 EP pass2/pass3（exit 1、零产物）上都被拒绝，`wait tick;`（`tick` 是变量）两侧正常，`TickIsPlainIdentifier` 的代码在 BP 上实跑输出正确。B 组用「同一条规则作用于被删行」的办法逐行复现，确认只动了 213 处绑定、期望字符串零改动。改动文档后复跑：BP 快循环 480/0/0（SKIP 2），TimingTest 在 pass2/pass3 上 21/21。
- 验收时补的收尾：`.agents/skills/penguinang-coding/SKILL.md` 教了三种 M0 已删除的写法（`wait 5 tick;`、`wait change(x)`、`wait <条件>;`）且关键字表里还有 `tick`——已改正（这是给 agent 写代码用的参考，教错语法会直接误导后续工作）；`scheduler.penguin` 两处注释和三个测试说明里的过时写法已更正。
- 验收时发现并落盘的新哨兵：`Tests/BasicTest/CallBeforeLaterSameNamedLocal.md`——同一块里先调用函数、后面才声明同名局部变量，EP 正常编译输出 2，BP 让后面的局部变量遮蔽整个块并崩溃退出 134。

### F2 · 派生视图与类型可变性统一（按 2026-11-24 实测矩阵修订）

**实测矩阵**（协调者用最小程序在 BabyPenguin、EP pass2、EP pass3 上实跑；两级 EP 表现一致）：

| # | 场景 | 应有行为 | BabyPenguin | EP |
|---|---|---|---|---|
| 1 | 可变基座上的派生链调用（`mut this` 方法里 `this.mid.leaf.inc()`；`h.mid.bump()`） | 通过，打印 2 | ❌ 错误拒绝 | ✅ |
| 2 | 可变枚举绑定上的载荷链（`e.some.inc()`、`e.some.v = …`，`e : mut Box`） | 通过，打印 11（载荷跟随枚举视图） | ❌ 拒绝 | ❌ 拒绝 |
| 3 | 不可变基座上的派生调用（`h.leaf.inc()`，`h : Holder`） | 拒绝 | ✅ | ✅ |
| 4 | 不可变枚举绑定上的载荷调用 | 拒绝 | ✅ | ✅ |
| 5 | 不可变的引用类型实参传给 `mut` 形参 | 拒绝 | ❌ 放行并改了对象 | ❌ 放行并改了对象 |
| 6 | 复合赋值经不可变派生基座（`h.leaf.v += 1`） | 拒绝 | ❌ 放行 | ✅ |
| 7 | 不可变接收者方法里写 `this` 的 Auto 字段 | 拒绝 | ✅ | ❌ 放行 |
| 8 | 数组 `set` 经派生接收者（`grid.at(0).some.set(1, 42)`） | 拒绝 | ✅ | ❌ 放行 |
| 9 | 元素类型不同的数组互相赋值（`array<i64>` → `array<i32>` / `array<i8>`） | 拒绝 | ✅ | ❌ 放行，按错误步长读出垃圾值 |
| 10 | 类型实参 immut→mut 的赋值（`List<RFoo>` → `List<mut RFoo>`） | 引用类型拒绝；值类型豁免；反向（丢弃可变性）合法 | ❌ 放行 | ❌ 放行（被 #11 的巧合部分掩盖） |
| 11 | 同一程序并用 `List<RFoo>` 与 `List<mut RFoo>` | 元素视图各随其类型 | ✅ | ❌ 共用特化，取决于出现顺序 |
| 12 | for 循环可变循环变量配不可变引用元素 | 拒绝 | ❌ 放行并改了元素 | ❌ 放行并改了元素 |
| 13 | 把无关类型绑定或写入：`let a : A = b;`（A、B 无关）、`a = b;`、`a.x = "text";`、`let c : Color = a;`、`let i : I = a;`（A 不实现 I）、`List<i64>` 赋给 `List<i32>` | 拒绝 | ✅ | ❌ **全部放行**，按错误布局读写 |
| 14 | 收窄与越界：`let x : i32 = big;`（i64 变量）、`let x : i32 = 7000000000;` | 拒绝 | ✅ | ❌ **放行并静默截断**（读出 -1589934592） |
| 15 | 类型测试 `lv is _utils.List<i64>`；类型实参是类时 `lf is _utils.List<mut RFoo>` | 真；可解析并求值 | ✅ | ❌ 结果为假；后者解析器内部错误 |

**#13–#15（2026-11-25，F2a 验收时发现，比此前所有问题都严重）**：**EP 自举编译器对赋值完全不做类型检查。** 绑定层里 `can_implicitly_cast` 只被函数实参、返回值、以及 `let` 绑定里一处「仅限函数类型」的检查调用；赋值语句和字段写入处一处都没有。所以字符串能写进 i64 字段、无关类的对象能互相赋值，编译通过后读出垃圾。历史上从来没有过赋值类型检查的报错文案，是长期缺口。此前的 #9（数组元素类型）和「`let` 对引用类型的宽松」都只是它的局部表现。之所以一直没被发现：测试套件里每个程序都同时在 BP 上跑（BP 会拒），EP 自己的源码又由 BP 在 pass1 检查；受影响的是**只用 EP 编译的用户程序**，以及原生 LSP（它用的是 EP 的绑定器，所以编辑器里不报这类错误）。

**对先前记录的更正**（先前几条是按推断归档的，以这张表为准）：

- 「EP 对非标识符接收者不检查」**只对数组魔法方法成立**（#8）；普通方法 EP 本来就按类型检查（#3、#4 两侧都拒）。
- 「实参可变性 EP 严」**不成立**：两侧都不检查（#5）。
- #6、#7、#9 是此前没有记录的漏洞。#9 由 F1 的测试扩面探针发现：M1 的 `ImmutableArrayRead`、`NestedArrayDefaultImmutable` 在 EP 上红，根因是 EP 把 `create_array(3, 7)` 里的字面量推成 i64、建出 `array<i64>`，又放行它赋给 `array<i32>`，于是 8 字步长的存储被按 4 字读（3 个 7 读成 `7,0,7`）。与 M1 的改动无关。
- **探针本身的更正**：第 3、4 行最初用的探针程序引用了类上并不存在的字段，编译器「拒绝」另有原因，不能当证据。归位测试用例时被运行器抓了出来（`DerivedMutCallOnImmutableBaseRejected` 在 EP 上报的是「没有这个成员」）。已用只含必要类的最小程序重测：第 3、4 行结论不变（两侧都拒，且是在调用行上按接收者检查拒绝）。

**分步实施**：

- **F2a · 小范围修正（两个编译器，先放宽后收紧）**，每处都是局部改动（位置来自侦察简报）：
  - BP #1：`BabyPenguin/SemanticInterface/ICodeContainer.cs` 约 2012-2015 行，读成员时若符号是 `MutableSymbolProxy` 且原成员为 Auto，返回带 `Mutable` 的视图类型。只做提升，不动不可变一侧。同一处也修好 BP 侧 #2 的调用一半。
  - BP #6：同文件约 452-467 行的复合赋值路径复用普通赋值的可变性检查（约 2536-2564 行）。
  - BP #10：`BabyPenguin/Type/IType.cs` 的 `CanImplicitlyCastTo` 补类型实参层面的判定（引用类型实参 immut→mut 拒绝；mut→immut 合法；值类型豁免）。
  - EP #8：`EmperorPenguin/src/bound/SemanticBindExprCall.penguin` 约 47-58 行，数组 `set`/`iter_mut` 的检查从「只查标识符绑定」改成按接收者类型。
  - EP #7：`EmperorPenguin/src/bound/SemanticBindBodies.penguin` 约 981-1001 行，基座是 `this` 时只在 `this` 可变（构造器或 `mut this`）才跳过检查。
  - EP #2：`EmperorPenguin/src/bound/SemanticBindExprMember.penguin` 约 670 行之后，载荷读出的视图跟随枚举值的可变性（声明为 `mut T` 的载荷恒可变）。
  - **设计取舍（规范空白，已向主人说明；2026-11-28 主人确认「这个设计没问题」）**：枚举载荷视图跟随枚举值的可变性——`06_Enum.md` 原本没有明文，现按「跟随」实施并作为最终规则：无标记载荷随枚举值的视图；`some: mut T` 恒可变；`some: !mut T` 恒不可变；泛型载荷 `some: T` 由类型实参决定。与类字段的 Auto 规则同构；AGENTS.md 里「Enum variant access returns immutable values，须先提取到可变局部」的提示随之更新。
  - 验证：#7 的收紧会波及只被 EP 编译的源码树，所以先记 LSP、工具、示例的基线再改。
  - **F2a 执行记录（2026-11-24/25）**：
    - 六处全部落地。另有一处**计划外但必要**的改动：EP 的 `resolve_type_specifier` 数组分支（`SemanticModel.penguin`）里裸 `array<T>` 的类型默认值原来是「可变」（只有 `!mut array<T>` 不可变）——M1 只在 `let` 绑定处拦了数组，类型层面的默认值没翻过来。把数组写检查改成按类型之后它才暴露，已改成「只有显式 `mut array<T>` 可变」，与其余类型和 BP 一致。上面「顶层的 `mutability` 保持现状」说的是变量/字段/返回值前面的 `mut`，与这一处无关。
    - EP-3 需要三个支撑改动才能区分「没写标记」和 `!mut`：`BoundEnumMemberDefinition` 加 `mutability`（Auto/Mutable/Immutable）与 `payload_is_generic_param` 两个字段，`SemanticBuildScopes.penguin` 与 `SemanticMonomorphizeSpecialize.penguin` 在构造时填。载荷类型是枚举自己的类型参数时（`some: T`），视图由类型实参决定（`Option<mut Leaf>` 可变、`Option<Leaf>` 不可变），不跟随枚举值——与类字段 `value: T` 的规则一致。
    - BP-3 的「实参是值类型」判定**必须看透到底**。施工队第一版把枚举一律算值类型，结果 `List<Box>`（Box 带 Leaf 引用载荷）能赋给 `List<mut Box>`，再经 `mut Box` 视图改到共享的 Leaf（协调者独立复现）。正确规则：基元算；枚举当且仅当每个载荷类型都是值类型；类当且仅当已被分类为值类且每个字段类型都是值类型；递归判断，成环按「不是」处理。BP 侧在 F2a 内修正，并补 4 个用例：`EnumWithReferencePayloadArgNotWidened`、`PayloadlessEnumArgWidened`、`ValueClassWithRefPayloadEnumFieldArgNotWidened`、`ValueClassArgWidened`。
    - LSP、工具、示例的源码**零修正**。LSP 会话测试实际是 21 个组合（不是 27），`tools-test` 17 项，示例冒烟 8 个目标，改前改后逐项一致。
    - 流程备注：后台任务有 60 分钟的硬时限，全量测试和两个单测要分开跑；新增注释用所在文件的既有语言（英文）。
    - EP 源码里约 20 处「BP read-view gap — plan M3 leftover 1」注释的理由已过时（BP 读成员现在跟随可变基座），对应字段可以在 F4 清理。
    - **协调者验收（2026-11-25，通过）**：16 组最小探针在 BP、EP pass2、EP pass3 上独立复核六处修正，两侧一致；深层规则另用 9 组探针在 BP 上验证（含引用载荷的枚举、嵌套、显式值类藏这种枚举都被拒；无载荷枚举、纯值类、字符串实参照常放行）。施工队报告的「枚举一律算值类型」漏洞已复现并在本步内修掉。
    - 验证数字（最终源码）：BP 快循环 497/3/0（SKIP 2）；BP 单测 83；pass1 发射通过，且重建出的自举产物与改动前逐字节相同；bootstrap 收敛；全矩阵 PASS 2102 / FAIL 43 / ERROR 0 / SKIP 235（共 2380，协调者复跑）；EP 单测 473。之后只动了测试：两个负例改成只有赋值、第二批修正了一处漏配的源文件参数（`ListElementTypeMismatchRejected`、`IsQualifiedGenericType` 用到 `_utils.List`，没带 `utils.penguin` 时 EP 是因为解析不了才失败的）、第三批归位——这 19 个 `TypeTest` 用例已用运行器在三个编译器上单独实测，状态与说明一致。归位后全矩阵的已知红是 62（2100 通过 + 62 红 + 235 跳过 = 2404）。
    - 施工队的一条实测提醒：`class P { box: Box = ...; }`（Box 带引用载荷）在两侧都会被自动分类成**引用类**——自动分类本来就会看穿枚举载荷。所以锁「类字段递归」那条分支要用显式 `impl IValueType` 的类。

- **F2t · EP 的赋值与初始化类型检查（新，2026-11-25 加入；排在 F2a 之后、F2c 之前）—— ✅ 2026-11-26 完成并提交（11c1d9a2 实现 / 4333e9ac BP 修复 / 9d5f5046 停放用例 / a03f1eb8 文档）**——修 #13、#14：
  - 在所有「把值存进带类型的槽位」的位置补上类型兼容性检查：带类型标注的 `let`（声明的类型对初值的类型）、赋值语句、字段写入、全局变量初始值、类字段初始值；函数实参与 `return` 已有类型检查，补的是字面量的范围检查。规则：两者是同一类型，或 `can_implicitly_cast(值类型, 目标类型)` 成立（数值拓宽、类到它实现的接口、函数类型到异步函数类型……），否则 E_TYPE_MISMATCH。
  - **执行记录（2026-11-25）**：第一个施工队做完基线与规则矩阵、写完大部分实现代码后被模型服务的使用上限中断（服务端原因），上下文丢失；由第二个施工队接手，接手时的半成品是 6 个 EP 文件、+563 行、未经验证。第二个施工队同样被使用上限中断（留下已通过 pass1 发射的实现），剩余工作由协调者直接完成：BP 的字面量范围检查、三个停放用例、文档、以及全部验证。
  - 实现要点（最终形态）：共用判定函数是 `SemanticModel.check_store_type`（按 `StoreSite` 区分七种位置，保留各界原有的错误码与文案），配套 `type_mismatch_reason`（同一类型或 `can_implicitly_cast`）、字面量按值的 `literal_mismatch_reason`、把字面量改写成目的类型的 `value_as_target_type`。接入点：`let` 初始化、赋值语句、全局变量初始值、类字段初始值（以上在 `SemanticBindBodies.penguin`）、函数实参与函数值实参（`SemanticBindExprCall.penguin`，并补上了原先从未检查的**泛型调用**两条路径）、`return`（`SemanticValidateControlFlow.penguin`）。`create_array(3, 7)` 配 `array<i32>` 标注的处理：在 `let` 绑定处按声明的元素类型给没有显式类型实参的 `create_array` / `create_array_with` 补上显式实参。
  - 为让 EP 自己的源码通过新检查做的三处修正：`utils.penguin` 的 `List._grow` 把「两个分支类型不同的 if 表达式」改写成 if 语句（BP 的规则本来就拒绝那种写法，只是 BP 编 EP 时没检查到那段函数体）；`type_mismatch_reason` 对「任一侧含未替换的模板参数」不下结论（与实参检查既有的放宽一致）；`BoundType._is_template_args_of` 补了 interface 分支（特化类里 `src: IIterator<T>` 的字段是「特化定义」表示，方法参数是「模板+实参」表示，原先认不出是同一种类型）。
  - **首次全矩阵暴露的 87 个“新失败”及其处置（2026-11-25，协调者接手后）**：第一轮全矩阵是 PASS 2075 / FAIL 110，其中 87 个不在预期清单里。逐类定位为四个原因，全部修掉：
    1. **常量整数表达式**（`let a : u8 = 1 + 2 - 4 * 3 / 2;`）：EP 把整数算术一律定成 i64，BP 按逐字面量的窄类型算（u8 环绕，结果 253）。处置：`type_mismatch_reason` 增加一条「两侧都是整数且值是**计算型表达式**（算术/逻辑/if/代码块）→ 放行」，让计算值按原语义截断；**叶子值**（变量、字段读、调用结果）与字面量仍严格检查——这正是 `NarrowingAssignmentRejected` 与越界字面量哨兵要的。接口/类/字符串等非整数不适用。
    2. **类到泛型接口的转换**（`RangeIterator` → `IIterator<i64>`、`_Fanout<T>` → `IChannel<T>`、`__SpawnFut` → `IFuture<i32>`）：原 `can_implicitly_cast` 的接口分支按 display_name 比较，而 vtable 的接口类型是**刻意简化过的裸名**（`IIterator`，不带类型实参，供 interface_id 全局使用），绑定层 `interface_impls` 里才是带实参的写法。处置：新增 `SemanticModel.implements_interface`，遍历绑定 impl、**把类模板参数按位置的类型实参代入**（`IChannel<T>` + `_Fanout<i64>` → `IChannel<i64>`）再 `is_same_type`；并补一条「接口名相同」的兜底（`#specializing` 注入的 `impl IDescribe` 与目标 `IDescribe`）。
    3. **接口→接口**（`IBar<u8>` → `IFoo<u8>`，接口可以 impl 另一个接口）：EP 没有接口继承，具体 vtable 由运行期决定，按原行为放行。
    4. **编译器内部/合成类型**（`__SpawnUnitFuture` 被放进 `IFuture<void>` 槽位，它根本没实现 IFuture，协程机制直接接线）：`__` 前缀的编译器保留名放行；**泛型实例**在接口一致性上给疑问利益（`#specializing` 条件注入的 impl 不在值的 def 上）。普通非泛型类仍然严格检查——这正是 `LetInitializerInterfaceNotImplementedRejected` 哨兵钉住的。
  - 另外两处源码级修正：`std/penguin/vector.penguin` 的 `push` 与 `utils.penguin` 的 `_grow` 同样的 if 表达式写法（改成 if 语句，`_grow(8)` / `_grow(this.cap * 2)`）；`Tests/GcTest/GcNoStackCoverRegionPin.md` 自己也有一份同样的 `new_cap` 写法（它只跑 EP，从没被 BP 检查过），改成两个分支赋值。
  - **此时全部 15 个探针类别复测通过**：Port/Challenge/Timing/MultiInput/Async/Example/Lsp/MtScheduler 的代表用例、四个 `#specializing` 元编程用例、以及类型检查哨兵（红的仍红）。
  - **最终全矩阵：PASS 2152 / FAIL 23 / ERROR 0（共 2419）。** 计划的是 21，多出的 2 个是 `AsyncTest/WaitNormalFunctionTest`、`AsyncTest/WaitWithResultTest`（pass3）——它们不是本步引入的 bug，而是一个**新暴露的既有跨编译器分歧**：`let a : i32 = wait test();`（`test() -> i32`）在 BP 里取调用的返回类型（i32），在 EP 里 `wait <返回整数的调用>` 被当成**定时等待**、绑定类型是 i64，所以新的赋值检查拒绝了 i32 标注。这两个测试一直没发现分歧，是因为两种解释下输出**恰好相同**（`wait test()` 当定时器时，截止时间就是 test 的返回值，`a` 读到的也是它）。处置：**不改测试迁就实现**，把它们作为预期红项记录下来（21 + 2 = 23），根因与转绿条件写在这里——EP 的 wait 绑定应当把 CALL 排除出定时路径（BP 的既有注释原文：“EXCEPT a CALL: `wait f()` waits on the CALL'S RESULT”），修好后这两个转绿、计数回到 21。
  - **BP 的 `i8 = 200` 修复**：`BabyPenguin/SemanticInterface/ICodeContainer.cs` 新增 `CheckIntegerLiteralFits`，在 `AddExpression` 拿到目标符号处按字面量的**值**检查目的整数类型的范围（字面量自身类型与目标类型相同时走另一条绑定路径，两处都查）。顺带堵上了 `let x : i32 = 2147483648;`、`let x : i64 = 18446744073709551615;` 这两个此前无人发现的同类漏洞。
  - **新发现、不属于本步范围的既有缺陷**（EP 的 IR 层数值转换，BP 全部正确）：有符号拓宽零扩展（`i32` 的 -1 赋给 `i64` 变量/字段读出 4294967295；`i8` 的 -3 赋给 `i16` 读出 253）；**连显式 `cast` 都零扩展**（`cast<i64>(i8 -3)` 得 253）；拓宽实参与拓宽字段写入在链接阶段失败。三者已按纪律落成 `## Skip` 停放用例：`Tests/TypeTest/SignedWideningSignExtends.md`、`ExplicitCastSignExtends.md`、`NumericWideningArgumentAndFieldCodegen.md`（期望值都在 BP 上实测过）。
  - 字面量的处理必须先于检查落地，否则 `let x : i32 = 7;` 这类写满全库的语句会被误拒（EP 现在把数字字面量一律绑成 i64）：整数字面量在放得下时取声明的整数类型；放不下报错（BP 会拒 `let x : i32 = 7000000000`）；浮点字面量赋给 `float` 合法；字符字面量赋给 `char` 合法。非字面量的收窄（i64 变量赋给 i32）一律拒绝。
  - 泛型调用里的字面量：`let a : array<i32> = create_array(3, 7);` 是文档里的标准写法，必须仍然可用且产出真正的 `array<i32>`（BP 是这样）。EP 现在从字面量把类型参数推成 i64。做法向 BP 的可观察行为对齐，动手前先用探针把 BP 在这类情形下的行为测清楚。
  - **本步不动可变性维度**：赋值处现有的可变性行为保持原样（哪些放行、哪些拒绝都不变），只补类型兼容性。可变性的收紧属于另一个待主人决定的问题。
  - 转绿：`ArrayElementTypesNotAssignable`、`ImmutableArrayRead`、`NestedArrayDefaultImmutable`，以及 `Tests/TypeTest/` 下的类型检查哨兵（第二批 9 个 + 第三批 8 个，见下表）。
  - 规则以「BP 拒绝的 EP 也必须拒绝」为准，但不是逐条照抄 BP：字面量的范围检查按**值是否装得进目的类型**来判，BP 自己在这一点上有一个漏洞（`let x : i8 = 200;` 放行），两个编译器一起修。BP 的其它行为（整数字面量定成「能装下的最小无符号类型」）不在本步改动范围。
  - 风险：这是给 EP 新增一整类检查，EP 自己的源码、标准库、LSP、工具、示例第一次受它约束——可能暴露出其中真实的类型错误，也可能暴露 BP 与 EP 隐式转换规则的差异。前者改源码，后者以 BP 为准修规则；每处都要逐条报告。验收清单全项都要跑（含 LSP、工具、示例的基线对比）。

- **F2c · EP 的类型身份与兼容性（✅ 2026-11-26 完成并提交 1b7b25fa）**：
  - #11：特化身份带上类型实参可变性——`serialize_bound_type_arg` 给可变实参加标记（不可变的保持逐字节不变）；`arg_is_same` **同一提交**同步纳入实参可变性（否则类型缓存 intern 的 `bad_folds` 自检会爆，`GlobalIndex.penguin:1251-1258`）。收集与特化创建不用改。
  - 改名工具 `Mangling.penguin` 的 `_mangle_pretty_arg`/`_mangle_unpretty_arg` 补 mut 实参分支，保住 `mangle(demangle(x)) == x`。
  - #10 的 EP 侧：`can_implicitly_cast` 补「实参层面 immut→mut → 拒绝；mut→immut 合法；值类型豁免」，其中「值类型」**用与 BP 相同的深层规则**（见 F2a 执行记录）。注意先后关系：现在 EP 上「`List<Box>` 赋给 `List<mut Box>` 后改到共享对象」之所以被挡住，只是因为 #11 的特化共用碰巧先绑了不可变的版本——**一旦拆开特化，这个洗白漏洞就会在 EP 上完全暴露**，所以深层规则必须和特化拆分在同一个提交里落地。
  - #9 的数组部分并入 F2t（赋值类型检查 + 字面量推断），不在这里重复。
  - 顶层的 `mutability` 与数组元素归一保持现状。
  - 影响面已核实很小（EP 自身源码与标准库里没有任何带 `mut` 的类类型实参；没有黄金测试断言特化名；没有代码并用 `C<T>` 与 `C<mut T>`）。不重建被 git 跟踪的 `Examples/edgedetect/libemperorpenguin-std.penguin-lib`（不可变实参的名字不变）。
  - #15：类型测试 `is` 对「带命名空间前缀 + 类型实参」的泛型类型失效（结果为假；类型实参是类时解析器内部错误）。BP 的行为已实测：`is` 问的是**对象自己的类型**——`List<mut RFoo>` 的对象即使经不可变元素的视图持有，`is List<mut RFoo>` 为真、`is List<RFoo>` 为假。EP 向它对齐；这依赖 #11 把两种特化分开，所以放在这一步。转绿 `IsQualifiedGenericType`、`IsQualifiedGenericClassTypeArgument`。

- **F2c 执行记录（2026-11-26）**：
  - `serialize_bound_type_arg` 给**可变**类型实参加 `mut:` 标签（不可变实参逐字节不变，单射性保持）；`arg_is_same` 同一提交比较同一个布尔（Auto 与 Immutable 都无标签、必须判等，否则 interner 的 `"S:"+mangle` 键与 `is_same_type` 错位触发 `bad_folds`）；`SemanticTypeInterner` 的**函数/数组/类型别名**实参键补 `M:`/`m:` 标签（类/枚举/接口键经 mangle 已自带）。
  - `Mangling.penguin` 的 pretty/unpretty 增加 `mut:` ↔ `mut ` 的往返分支；`make tools-test` ALL PASSED（含 539 个 libmeta 实例往返与一个真实 `_utils.List<mut RFoo>` 特化名）。
  - `can_implicitly_cast` 新增类型实参规则（`same_generic_structure` + `type_args_mutability_compatible`）：丢弃可变性允许；获得可变性在引用类型实参上拒绝、**深层值类型**（基元；枚举看全部载荷；值类看全部字段；成环算「不是」；嵌套递归）豁免。同时把上一轮「接口→接口一律放行」收窄为**仅不同结构放行**，避免同结构上刚被拒的实参方向被洗白。
  - `is`：`_utils.List<i64>` 这类**命名空间限定的类型**在绑定层是 member_access（原先 `is` 只认 identifier，落进常量 false），现按 type_sym 发 isinstance；运行期 type_id 用特化 def 自己的短 mangle 名（与布局名一致）/ 模板+实参用实参 mangle，于是 `is C<mut T>` 与 `is C<T>` 自然区分；非抛错的泛型实参解析补上 `mut`/`!mut`/`auto` 前缀（原先 `<` 被当比较、流跑到输入末尾 → `E_INTERNAL: Invalid advance`）。
  - **连带修改**：`spawn_type_spec` 的 force_mut 被用在类型实参位置（21 处），拆开身份后产生 `IFuture<mut i64>` 与 `IFuture<i64>` 两侧不一致，新增 `spawn_type_spec_ex(bt, false)` 保留实参自身可变性。
  - 验证：BP 快循环 521/3/0；BP 单测 83/83；pass1；bootstrap 收敛（exe md5 不变、pass3/lib 随特化集合更新、**std dynlib 逐字节不变**）；全矩阵 **2177 通过 / 7 红 / 0 错误**（7 个正是允许清单）；EP 单测 473/473；LSP 21/21；tools-test 全过；示例 8/8。特化名 842 个未变（EP 自身源码无 mut 类类型实参），pass3.ll +5010 行 / +0.46%。
  - 已知残留：`let lm : List<mut RFoo> = new List<RFoo>();` 这类「特化 def 对模板+实参」且实参可变性不同的赋值仍按同结构放行（特化 def 不携带实参列表）；要收紧需把实例实参存到特化 def 或解码 mangle，留后续。
  - `Examples/edgedetect/libemperorpenguin-std.penguin-lib`（被 git 跟踪、10 月 18 日的旧产物）未动也无需动：它的内嵌源码仍用已退役的 `#__load`/`#__store`，任何当前编译器消费它都会报 unknown meta function——与 F2c 无关的独立遗留。

- **F2d · 实参可变性检查（两侧，迁移面最大，放最后）—— ✅ 2026-11-27 完成**：#5。BP 改 `convertParams`（类型名相同分支里补判定）；EP 把数组专用的实参规则推广成通用规则。前置：F2a 的读路径放宽先落地（否则载荷读出的临时值会被批量拒绝）；EP 源码里已有违规调用点要先清（侦察粗筛确认 6 处，另有约 50 处复杂表达式实参未核；非接收者的可变引用形参共 415 个）。
  - **F2d 执行记录（2026-11-27）**：
    - 规则：调用边界上「形参显式 Mutable + 实参显式 Immutable + 实参不是深层值类型」→ `E_MUTABILITY`；任一侧 Auto 放行；丢弃可变性合法；深层值类型豁免（复用 F2c 的判定：BP `TypeStructure.IsDeepValueType`（`MutViewReachesNoSharedReference` 的公开包装）、EP `BoundTypeRegistry.deep_value_type`）；只判顶层，参数类型内部的实参可变性仍由 F2c 的 `type_args_mutability_compatible` 负责。
    - BP：`ICodeContainer.convertParams` 新增 `CheckArgumentMutability`，在「类型名相同」早退分支之前判定；`convertParams` 增加 `receiverCount` 参数，构造器的 `new` 对象与数组内建方法的接收者槽位不参与（普通方法调用的 `funcVar.TypeInfo` 本来就不含接收者）。一处接入覆盖普通调用/方法调用/函数值调用/构造器/数组内建；BP 的 spawn 不支持带参，无需接线。
    - EP：`BoundTypeRegistry.mut_argument_violation` + 三个接入点——`check_argument_types`（把原数组专用规则推广，基于 `check_store_type` 改写前的原始 `arg_type`）、`check_fun_value_args`、`SemanticBindExprCastNew` 的构造器实参检查；spawn 的实参经 `bind_expression` 走普通调用路径，自动覆盖。
    - 源码迁移（29 文件）：35 处调用点加 `cast<mut T>(...)`（仓库既有惯用法，改前已有 229 处）；8 个只读 helper 的 `mut` 参数去掉；3 处存储型签名改 `!mut`（`TokenStream.tokens` 字段+构造参数、`Parser.new` 的 tokens、`RoutineContext.target`）；`dynlib.penguin` 两处 backfill 调用加 cast；`Tests/GcTest/GcNoStackCoverWriteChain.md` 的 `let o = new t.Outer(...)` 显式标注 `: mut t.Outer`（不改期望输出）。
    - 一处语义决定：EP 的 `new <枚举变体>`（`new Option<T>.none()` 等）绑定类型原本是 **Immutable**，与类 `new` 的 Mutable 不一致；施工队把它对齐成 Mutable（`enum_type` 不变，IR/布局不变），一次性消掉约 25 处 `new Option<...>` 实参的 cast。类 `new` 早已是 Mutable，属于一致性修正。
    - 用例：`ImmutableRefArgToMutParamRejected` 转绿并改写 Description；新增 4 个钉住用例（`MutableRefArgToMutParamAccepted`、`ImmutableValueArgToMutParamAllowed`、`ImmutableRefArgToImmutableParamAccepted`、`ImmutableRefArgToMutCtorParamRejected`）；`docs/{en,zh}/specifications/03_DataTypes.md` 补「每个调用边界上的实参可变性」。
    - 验证：bootstrap 收敛（exe `5b901365…`、lib `3bd381d8…`、std `84b79cae…`，复跑一致）；全矩阵 **PASS 2210 / FAIL 4 / ERROR 0 / SKIP 247（2461）**，4 红恰为 `BasicTest/CallBeforeLaterSameNamedLocal`（BP）与 `ListForTest/ListForMutableLoopVarOverImmutableRefElementRejected`（三侧）；BP 快循环 532/2/0/5（协调者独立复跑，539 组合）；BP 单测 83/83；EP 单测 473/473；LSP 21/21；`make tools-test` ALL PASSED；示例 8/8。
    - 验收时发现的**同规则残留 → F2d-b（✅ 2026-11-27 同日完成）**：枚举变体构造的载荷是一个同样的存值边界。
      - 原状：`enum Box { some: mut RFoo; }` 的 `new Box.some(f)` 与 `Option<mut RFoo>` 的 `new Option<mut RFoo>.some(f)` 都仍接受不可变引用 `f`，`b.some.setVal(99)` 能改到 `f`（两个编译器实测都打印 99）。仓库里唯一的 `mut` 枚举载荷用例 `Tests/EnumTest/EnumVariantDirectAssignTest` 传的是 `new Foo()` 临时值（Mutable），不受影响。
      - BP：`NewExpression` 枚举分支在 `BindValueForSlot` 之后调用 `CheckArgumentMutability(..., "enum payload")`。BP 的枚举载荷在 pass 1 用 `useImmutableAsDefault: false` 解析：无标记载荷是 Auto（不触发），`some: mut T` 与特化后的 `Option<mut T>` 是 Mutable（触发）。
      - EP：`try_bind_enum_variant` 用 `mut_argument_violation` 判定。泛型构造时 `bt.type_definition` 仍是模板、`member.member_type` 是类型参数 `T`，改为通过 `resolve_specialized_container_def` 查特化兄弟定义、按变体名取**代入后**的 `member_type`；`specialize_enum_def` 补 `msym.location`，让诊断指向载荷声明。
      - 无标记载荷（`some: T`）**刻意不查**：与「赋值处 immut→mut 宽松」的主人不收紧决定、类字段 `new Holder(f)` 的现状一致；已验证仍编译并打印 99。`!mut` 载荷同理。
      - 用例：`EnumMutPayloadImmutableRefRejected`、`EnumGenericMutPayloadImmutableRefRejected`（编译失败，三侧）、`EnumMutPayloadMutableRefAccepted`（合法方向，打印 99，三侧）。
      - 验证：bootstrap 收敛（exe `5b901365…` 不变、lib `adb51cac…`、std `84b79cae…`，pass4==pass5）；全矩阵 **PASS 2219 / FAIL 4 / ERROR 0 / SKIP 247（2470）**，4 红不变；BP 快循环 535/2/0/5（542）；BP 单测 83/83；EP 单测 473/473；`make tools-test` ALL PASSED；LSP 与示例全绿。
      - 残余：EP 的特化载荷类型靠「按 mangle 名查全局特化定义」，若某个构造点没有任何特化定义（正常类型注解/`new` 站点会在 pass 3 注册）会保守回退到模板类型而不触发；`NewExpression` 没有 SourceLocation，实参不是变量时诊断位置回退到载荷声明处（`Option` 的载荷声明在 `core_builtin.penguin`，消息里带变体名与类型，仍可定位）。

- **F2e · EP 数值转换补齐（✅ 2026-11-28 完成；F2i 的三个停放哨兵收尾）**：
  - 统一 helper `coerce_numeric(resolved, from_ir_type, to_llvm_type)`（`LLVMValues.penguin`，取代 `coerce_int`）：整↔整（sext/zext/trunc，按源 IR 类型判符号）、整→浮点（`sitofp`/`uitofp`）、浮↔浮（`fpext`/`fptrunc`）、浮→整（`fptosi` 兜底）；非数值对回退 `coerce_operand`（ptr/struct/string 行为不变）。`effective_numeric_llvm_type` 保留「注册类型覆盖」（icmp 的 i1 / bool→i8）。
  - 接入点：`emit_assign`、`emit_ret`、`emit_cast`、`emit_unaryop`、`emit_binop`（算术与比较）、`emit_global_store`、`emit_wrmbr`、enum payload 写入、array fill/set、`coerce_arg` 与 array 内建调用。
  - `emit_binop` 比较：不再按左操作数类型强转，先求数值公共类型（double > float > 较宽整数，同宽取左），两侧各自按源 IR 类型转换；混合宽度整数比较不再截断右侧。
  - `GLOBAL_STORE` 的存储类型改查 `global_ir_types` 预收集表（`EmitPlan.build_global_type_table`），不再用值自身类型。
  - 浮点全局字面量初始化不再被 `zeroinitializer` 吞掉（`LLVMGlobals` 新增 float 分支 + `normalize_float_literal`；`let g : f64 = 1.5` 原来读出 0）。
  - `SemanticBindExprLiteral.bind_binary`：混合整数/浮点**算术**提升到浮点类型（f64 优先），对齐 BP（`1 + f` 是 double 2.5；`let x : i32 = 1 + f` 报类型错）；只在结果本身是数值时提升，避免 `"f64:" + d` 字符串拼接被误提升（首轮矩阵抓到的回归，已修）。
  - 三个停放哨兵解封并改写说明：`SignedWideningSignExtends`（字段写 `-1` 不再 4294967295）、`NumericWideningArgumentAndFieldCodegen`（i8→i16 实参、i32/f32→double 实参与字段写入不再链接失败）、`FloatComparedWithIntegerLiteral`（`f > 1` 正常）。新用例：`MixedFloatIntArithmetic`、`MixedIntFloatComparison`、`GlobalNumericStore`。
  - EP 单测黄金文本更新 2 处（均为正确 IR）：枚举 i32 载荷拓宽 `zext`→`sext`；混合宽度比较提升到 i64（不再截断右侧 `n`）。
  - 验证：bootstrap 收敛（exe `23e8a49d…`、lib `2c750845…`、std `f8377067…`，pass4==pass5）；全矩阵 **PASS 2237 / FAIL 4 / ERROR 0 / SKIP 238（2479）**；BP 快循环 541/2/0/2（545）；BP 单测 83/83；EP 单测 473/473；tools ALL PASSED；LSP 26/26、示例 10/10；同一输入两次发射 md5 一致。
  - 残余（已落停放哨兵，**→ F5 已全部修复并解封，见下**）：
    - `Tests/TypeTest/CharGlobalInitializer`：EP 的静态全局发射没有 `char` 分支，`let g : char = 'A'` 落进 `zeroinitializer`，读出 NUL；BP 正确。
    - `Tests/TypeTest/UnsignedToFloatConversion`：EP 的 `can_widen_primitive` 四个无符号源的 arm 都缺 `F32`/`F64` 目标（BP 的 `implicitlyCastOrders` 允许），隐式 `u32 -> f64` 被拒；显式 `cast<f64>(u)` 已可用（`uitofp`）。
    - 语义差异（记录，不修）：混合宽度整数比较 EP 提升到较宽类型，BP 按左操作数类型截断；EP 在右侧值超出左侧范围时更正确。
    - 已核实**不成立**的怀疑：虚调用/构造器/fun 值调用的数值拓宽实参（`i.scale(3)`、`new Sq(5)`、`g(4)` 都正确输出）；f32/f64 混合算术两个操作数顺序都会提升到 double（BP 一致）。

**赋值处 immut→mut 的收紧（主人 2026-11-26 标记后续处理；2026-11-28 明确「下一轮做」）—— ✅ 2026-11-28 完成（F7，见文末）**：实施前的现状是两侧并不一致：BP 只在右值是一个不可变**变量**时拒绝（`let a : mut RFoo = f;` / `b = a;` 报 E_MUTABILITY），右值是成员读取或调用结果时放行；EP 因为原本没有赋值检查，两种都放行（F2t 只补了类型兼容性，没有动可变性）。规范文字要求引用类型 immut→mut 拒绝，但编译器自己的代码大量依赖「先提取到可变局部」的写法（CLAUDE.md 记录的模式），收紧需要一轮全库摸底与迁移。**F7 已完成全库迁移**；`docs/{en,zh}/specifications/03_DataTypes.md` 的《赋值兼容性》现在写「已执行」的统一规则。`array<mut T>.set` / `create_array<mut T>` 的值槽同一规则（F3-A 的定向豁免已删除）。

。现状三方分歧：规范写 i32、BP 用「能装下的最小类型（从无符号起）」（`7` 是 u8，导致 `let mut c = 1; c = 300;` 在 BP 上编译失败）、EP 一律 i64。统一目标：**不带标注的整数字面量按 i32**；放不进 i32 的值退回 i64/u64（按值判断）；带标注的槽位仍按 F2t 的按值规则适配（`let x : u8 = 5` 合法，`let x : u8 = 300` 拒绝）。这是一次**大改动**（两个编译器的字面量绑定、二元运算的类型推导、大量既有测试的期望），单独一步 **F2i**，排在 F2c 之后，验收按完整清单。

**整数字面量的默认类型：统一为 i32（主人 2026-11-26 决定）**（✅ 2026-11-27 完成并提交 6c1d58be）

实现要点：BP 的 `ResolveLiteralType` 与 EP 的 `bind_constant` 都改为 i32 →（放不下）i64 →（再放不下）u64，按**值**判断；三者都放不下报错（此前 BP 会把 20 位字面量吞成 float `2E+19`）。带标注的槽位沿用 F2t 的按值适配。BP 的二元**比较**改为取**共同（更宽）**类型（原先取第一个操作数类型），于是 `1 < u64v`、`i32v < u64v` 可用；所有存值位置（let/赋值/各类实参含构造与数组接收者/返回/字段与枚举载荷写入/字段初始值）让放得下的字面量取目的类型，`-<字面量>` 折叠成带符号常量。EP 的 `bind_binary` 把每个整数字面量操作数（含取负）重定型为第一个非字面量整数操作数的类型。

**i32 默认值暴露出的三个底层缺陷（本步一并修掉）**：
1. **EP 的整数转换一律 zext**（不区分符号）——`== -1` 读出 4294967295，同样的零扩展曾让 libc `strlen` 拿到元数据指针。新增 `coerce_int`（按来源 IR 类型 sext/zext/trunc，i1 特例），assign / return / cast / 实参都走它。**顺带修好了两轮前停放的 `ExplicitCastSignExtends`**（下一步提交里解封）。
2. `coerce_arg` 缺通用整数分支（i32 实参传 i8 形参）。
3. **EP 的构造实参完全不检查类型**——`new Rom(1024)` 把 i32 常量塞进 u64 形参，tinyriscv 模型跑飞；现按 `check_store_type(StoreSite.argument)` 检查。

改过的既有测试（逐条）：`DeclarationTests` 的推断断言 u8→i32；`IRBasicTest`/`LLVMTest`/`BoundTreeExpressionTest` 的黄金文本（逐条确认只差字面量派生类型 i64→i32 与新增 sext 后重生成）；`GcStructHomeValueClass`（`new t.Rec(i, s)` 的 i64 实参传 i32 形参是真实类型错误，改 cast）；`LspTest/InlayHints`（`: i64` → `: i32`）。

新增用例：`IntegerLiteralDefaultsToI32`、`IntegerLiteralWidensWhenAnnotated`、`LargeIntegerLiteralFallsBackToI64`、`IntegerLiteralBeyondU64Rejected`、`MixedWidthComparisonPromotes`（含 `while (i < a.size())` 惯用法）；`FloatComparedWithIntegerLiteral` 用 `## Skip` 停放（EP 浮点与整数字面量比较链接失败，**改前既有**）。

验证（协调者在最终树上整跑，非分片）：BP 快循环 526/3/0；BP 单测 83/83；pass1；bootstrap 收敛；全矩阵 **2192 通过 / 7 红 / 0 错误（2449 组合）**——7 个与基线逐一相同，说明 i32 默认值没有引入新红；EP 单测 473/473；LSP 21/21；tools-test；示例 8/8。

**遗留（均为改前既有，本步未扩大）**：EP 的**字段写入**路径仍零扩展（`c.x = y` 的 i32 -1 → i64 读出 4294967295，`SignedWideningSignExtends` 只剩这半条）；拓宽实参与拓宽字段写入在链接阶段失败（`NumericWideningArgumentAndFieldCodegen` 仍停放）；EP 浮点与整数字面量比较链接失败；EP 大 u64 打印按有符号输出；EP 的比较仍按左操作数类型转换（`i < u64 size` 会截断，属既有跨编译器差异）；BP 的 `i32 → u64` 拓宽按符号扩展（刻意选择，代码注释标明）。

**`wait <call>` 的语义（主人 2026-11-26 决定，本步 F2w）**：

- 被调函数返回**整数类型**（i8…u64）→ `wait f()` = **定时等待**，把返回的数值当作 tick 数等那么久（当前 EP 的行为；BP 需要改）。
- 被调函数返回 **`IFuture<T>`** → `wait f()` = 等这个 future 的结果（结果类型 T）。
- 被调函数是 **stateful（函数体里有 wait/yield，隐式 async）且返回的不是 IFuture**（例如 `fun sf() -> i64 { wait; return 5; }`）→ **编译错误**，报错推荐 async 函数返回 `IFuture`。
- 非调用的操作数不变：`wait n;`（整数表达式）仍是定时等待；`wait ev` / `wait chan` / `wait port` 不变。
- 两个既有测试随之调整：`AsyncTest/WaitNormalFunctionTest`（`test()` 无状态、返回 1 —— 新规则下仍是定时等待 1 tick，输出不变）；`AsyncTest/WaitWithResultTest`（`test()` 里有 `wait;`，stateful → 新规则下是错误，按新惯用法改写）。新增哨兵覆盖「stateful 函数返回非 IFuture → 编译错误」与「IFuture 返回值的 wait 取结果类型」。

**F2w 执行记录（2026-11-26，✅ 完成并提交 e419219d）**：

- 两个编译器都按上表实现。BP 用本遍既有的 `IdentifyAsyncFunction`（显式 async / `!async` 抑制 / 函数体含 wait/yield / 经调用链传递都已算好）判定 stateful；EP 没有任何按函数的挂起标记（只有整单元的 `has_suspension`），新增一套按需 AST 扫描（wait/yield、体内调用的尽力解析、访问栈防环），解析不到的被调者按非 stateful 处理（与 BP 的尽力分析一致）。
- 两个必要的前置/连带改动：**BP 的隐式 wait 简写**（裸调用 stateful 函数 `f();` 会被改写成合成 wait）加了 `IsImplicitWait` 标记，否则新规则会把文档里的简写误判成错误（`ImplicitWaitTest` 一族会大面积变红）；**`WaitAllTest` 必须改写**——它原来的 `wait test();` 里 `test()` 是 void 且 stateful，新规则下必然编译失败，改成 `async test()` + `wait` 那个 future，保留原意。
- `WaitNormalFunctionTest` 的标注从 `i32` 改成 `i64`：定时等待表达式的类型是定时器的 i64，而不是被调函数的 i32（输出不变）。`WaitWithResultTest` 同样改成「`async` 起 job + wait 那个 IFuture」。
- 规则空白角落保持现状并记录：`wait f()` 里 `f` 无状态、返回既非整数也非 IFuture（如 string）→ 普通顺序调用取值，不报错。
- 函数值调用（`async_fun<T>` 变量）有意不判 stateful：调用点看不到函数体，且 `ImplicitCastForFunToAsyncFunTest` 钉住了现有行为。
- 验证：BP 快循环 521 / 3 红（恰为那 3 个既有红）/ 0 错误；BP 单测 83/83；pass1 发射；bootstrap 收敛；全矩阵 **2163 通过 / 21 红 / 0 错误**（21 与清单逐项一致，`WaitNormalFunctionTest`、`WaitWithResultTest` 转绿）；EP 单测 473/473；LSP 21/21；tools-test 全过；示例 8/8。三个新用例补了 Pass1（标准 skip guard），最终树在四个编译器上复跑 AsyncTest 全绿。

**其它主人的决定（2026-11-26）**：已知红保持为生效的哨兵（不停放）；后续继续用 subagent 工作方式（任务书写全、要求每步写进度文件）。


**归位的测试用例**（2026-11-24 已归位并提交；每个的「现状」都经协调者用测试运行器在 BabyPenguin、EP pass2、EP pass3 上实测，与下表一致）：

| 用例 | 归位目录 | 现状 | 转绿于 |
|---|---|---|---|
| MutArgElementViewSurvivesEarlierImmutableArg | GenericTest | BP 绿、EP 红 | F2c |
| ImmutableArgElementViewNotUpgradedByMutArg | GenericTest | BP 绿、EP 红 | F2c |
| ImmutableArgNotWidenedByAssignment | GenericTest | 三侧红 | F2a（BP）、F2c（EP） |
| MutableArgDroppedByAssignment | GenericTest | 三侧绿（钉住合法方向） | — |
| ValueArgWidenedByAssignment | GenericTest | 三侧绿（钉住值类型豁免） | — |
| ListForMutableLoopVarOverImmutableRefElementRejected | ListForTest | 三侧红 | F3-B |
| ArrayElementTypesNotAssignable | ArrayTest | BP 绿、EP 红 | F2c |
| DerivedViewChainFollowsMutableBase | MutabilityTest | BP 红、EP 绿 | F2a |
| EnumPayloadChainOnMutableEnumAllowed | MutabilityTest | 三侧红 | F2a |
| DerivedMutCallOnImmutableBaseRejected | MutabilityTest | 三侧绿（钉住） | — |
| EnumPayloadMutCallOnImmutableEnumRejected | MutabilityTest | 三侧绿（钉住） | — |
| CompoundAssignThroughImmutableDerivedRejected | MutabilityTest | BP 红、EP 绿 | F2a |
| ImmutableThisWritesOwnFieldRejected | MutabilityTest | BP 绿、EP 红 | F2a |
| ImmutableRefArgToMutParamRejected | MutabilityTest | 三侧红 | F2d |
| ArraySetThroughDerivedReceiverRejected | ArrayTest | BP 绿、EP 红 | F2a |
| CallBeforeLaterSameNamedLocal | BasicTest | BP 红、EP 绿 | 不在本轮内（BP 调用绑定器对非函数被调用方崩溃，见 F1 记录） |

第二批（2026-11-25 暂存在 `/tmp/f2probe/sentinels2/`，F2a 提交后归位到 `Tests/TypeTest/`；11 个都是 BP 绿、EP 红，BP 一侧已逐个实测）：

| 用例 | 覆盖 | 转绿于 |
|---|---|---|
| LetInitializerTypeMismatchRejected | 无关类初始化 `let a : A = b;` | F2t |
| LetInitializerEnumFromClassRejected | 类对象初始化枚举变量 | F2t |
| LetInitializerPrimitiveFromReferenceRejected | 引用对象初始化 i64 变量 | F2t |
| LetInitializerInterfaceNotImplementedRejected | 未实现接口的类赋给接口变量 | F2t |
| AssignmentStatementTypeMismatchRejected | 赋值语句 `a = b;` | F2t |
| FieldWriteTypeMismatchRejected | 字段写入 `a.x = "text";` | F2t |
| NarrowingAssignmentRejected | i64 变量赋给 i32 | F2t |
| OutOfRangeLiteralRejected | 越界字面量 `let x : i32 = 7000000000;` | F2t |
| ListElementTypeMismatchRejected | `List<i64>` 赋给 `List<i32>` | F2t |
| IsQualifiedGenericType | `lv is _utils.List<i64>` 应为真 | F2c |
| IsQualifiedGenericClassTypeArgument | 类型实参是类时 `is` 应可解析并给出对象自身的类型 | F2c |

第三批（2026-11-25 暂存在 `/tmp/f2probe/sentinels3/`，与第二批一起归位到 `Tests/TypeTest/`）。它们是协调者为了给 F2t 建立规则矩阵，把 BP 在各种字面量与转换组合下的行为实测出来之后落的；前 7 个 BP 绿、EP 红，最后一个三侧全红：

| 用例 | 规则 | 现状 | 转绿于 |
|---|---|---|---|
| OutOfRangeLiteralArgumentRejected | 实参位置的越界字面量（`f(300)`，形参 u8） | BP 绿、EP 红 | F2t |
| OutOfRangeLiteralReturnRejected | 返回位置的越界字面量（返回 i32 却给 7000000000） | BP 绿、EP 红 | F2t |
| NegativeLiteralIntoUnsignedRejected | 负字面量赋给无符号（`u64 = -1`，取负的字面量是单独一条路径） | BP 绿、EP 红 | F2t |
| FloatLiteralIntoIntegerRejected | 浮点字面量赋给整数 | BP 绿、EP 红 | F2t |
| FloatNarrowingAssignmentRejected | double 变量赋给 float | BP 绿、EP 红 | F2t |
| CharLiteralIntoIntegerRejected | 字符字面量赋给整数（EP 打印 97） | BP 绿、EP 红 | F2t |
| IntegerLiteralIntoBoolRejected | 整数字面量赋给 bool | BP 绿、EP 红 | F2t |
| LiteralOutOfRangeForSignedByteRejected | `let x : i8 = 200;` | **三侧全红**：BP 也有漏洞（它把 200 定成 u8，又认为 u8 可以转 i8；只看字面量自己的类型，不看目的类型的范围） | F2t（两个编译器一起修） |

另外，F2a 的四个深层规则用例里两个负例（`EnumWithReferencePayloadArgNotWidened`、`ValueClassWithRefPayloadEnumFieldArgNotWidened`）在 EP 上是如实的红（赋值被放行），到 F2c 转绿；类字段递归那条用显式声明 `impl IValueType` 的类 `Q` 来锁——施工队实测发现自动分类本来就会看穿枚举载荷，普通写法的类会被分成引用类，锁不住那条分支。

另外，2026-11-25 接手 F2t 时又确认了两个同样不检查的位置，已提交哨兵（`c` 开头那次的下一个提交）：`ClassFieldInitializerTypeMismatchRejected`（`class A { x: i32 = "text"; }`）、`GlobalInitializerTypeMismatchRejected`（全局变量 `let g : A = new B();`，读出垃圾值 0）。两个都是 BP 绿、EP 红，改前状态已实测，归 F2t 转绿。

已知红的数量变化（重新核算）：F2a 后 23 → 第二、三批归位后 62 → 追加这两个位置后 66 → F2t 后 21 → F2c 后 7 → F2d 后 4 → F3-B 后 2（`CallBeforeLaterSameNamedLocal` + 同族的 `TwoSameNamedUntypedLoopVars`，两条都是 BP 名字解析缺陷、都不在本轮内；F3-B 期间用 10 月 23 日的发布版 BP 复现确认是既有问题）→ **F6 后 0**（主人 2026-11-28 指示修复这两条，见文末 F6 记录）。数字大是因为每一个复现都按仓库纪律落成了用例，每一项都在上面几批的表里有归属。每个里程碑验收时按这些表核对。

另：`ImmutableArrayRead`、`NestedArrayDefaultImmutable`（M1 的两个数组测试）在 EP 上因 #9 是红的，已把 Pass2/Pass3 加进 Apply To 作为已知红，F2c 转绿。

归位后全矩阵的已知红合计 **29 个组合**，在各自修复落地前属于预期：GenericTest 7（特化共用 2×2、类型实参赋值 3）、ListForTest 3（循环变量）、ArrayTest 8（数组元素类型 2、数组派生 `set` 2、M1 两例 4）、MutabilityTest 10（派生链 BP 1、载荷链 3、复合赋值 BP 1、`this` 写 EP 2、实参 3）、BasicTest 1。F2a 完成后应降到 19（EP 16 + BP 3）。后续每个里程碑的验收都按这张表核对「哪些红是预期的、哪些该转绿了」。

**验证面**：EP 的绑定器一变，受影响的不只是测试套件——仓库里还有只被 EP 编译、从未受 BP 检查的 PenguinLang 源码树：`MagellanicPenguin/LspServer/`（15 个文件，原生 LSP）、`EmperorPenguin/tools/`（4 个）、`Examples/`（22 个）。CI 只跑 `make lsp tools` + `make test`，不编示例。F2 各步的验收包含 `make lsp tools`、LSP 会话测试（`Tests/LspTest/` 27 例，`--compilers prebuilt`）、`make tools-test`、示例冒烟编译，并且先在改动前记一遍基线。

### F3 · 迭代器接口一致性（侦察完成，范围已定）

侦察结论（两个编译器的 `iter`/`iter_mut` 全量签名、for-in 解糖、测试覆盖）：

- **`iter()` 是只读路径，必须能在不可变容器上调用**——`IIterable` 接口注释（两侧镜像一致）与 `Tests/ListForTest/ListForImmutableContainerRead.md` 的说明都这样写。
- 偏离这条规则的 `iter`：`std.Hashmap.iter(mut this)`（同类的 `iter_keys`/`iter_values` 都是 `this`）；三个调度器里的 `_ChanList.iter`、`MultiInput.iter`（均 `mut this`，而 BP 侧 `MultiInput.iter` 是 `this`）。
- **迭代器游标字段的 `mut` 是多余的**：游标只在 `next(mut this)` 里写。M3 因「经接口虚表分派时接收者视图的约定没审」保留，这次用探针程序实测后再降。
- EP 源码 141 个 for-in 的循环变量全部不可变，`iter_mut()` 的真实调用点只有 4 处且都在可变视图上——改 `iter` 接收者不会牵连调用点。

本批范围（按依赖顺序分成几个独立提交；整体排在 F2 之后，因为循环变量的绑定检查要复用 F2 统一后的赋值规则）：

- **F3-C · `iter` 读入口统一只读接收者**：`std.Hashmap.iter`、三个调度器的 `_ChanList.iter` 与 `MultiInput.iter`，`mut this` → `this`。调度器源码有改动，跑 `gc-bench`。
- **F3-D · 游标字段降级**：探针验证通过后把游标字段的 `mut` 去掉（EP 10 处、BP 6 处，外加 BP `RangeIterator` 多声明成 mut 的 `start`/`end`）。
  - **F3-C/D 执行记录（2026-11-28，✅ 两部分完成）**：
    - F3-C：`std.Hashmap.iter`、三个调度器的 `_ChanList.iter` 与 `MultiInput.iter` 的 `mut this` → `this`（`iter_mut` 保持 `mut this`）；`_ChanListIterator.new` 的 `list` 参数随之从 `mut _ChanList<T>` 改成 `_ChanList<T>`（构造只读 `list.head`，不改会在 F2d 的实参检查处报错）。BP 的 `MultiInput.iter` 本来就是 `this`，未动。仓库内没有依赖 `Hashmap.iter` 写权限的调用点。
    - F3-D：探针（直接持有 / 经接口虚表 / for-in 解糖 / 不可变容器绑定）基线跑通后，游标字段全部降级成功、0 保留：EP 11 类 13 字段（`_ListIterator.cursor`、`_VectorIterator.cursor`、三个 HashMap 迭代器 `cursor`、`StringSplitIterator.pos/done`、`RangeIterator.current`、`ArrayIterator.current`、`StringLineIterator.pos`、三份 `_ChanListIterator.cur`），BP 4 类 7 字段（`ListIterator.current`、`StringSplitIterator.pos/done`、`RangeIterator.start/end/current`、`ArrayIterator.current`）。过期的 `interior:` 游标注释改成普通说明；`MultiInput.sources`、协程 `AtomicI64`/`context` 等真正的内部可变状态保留。全库审计未发现被 `next` 之外读写的游标字段。
    - 用例：`Tests/StdlibTest/StdHashMapIterOnImmutable`（不可变 `std.HashMap` 上的 `iter()`/for-in/`iter_values`/`iter_keys`，Pass3，输出逐字节）。
    - 验证：bootstrap 收敛（exe `23e8a49d…`、lib `2c750845…` 不变——调度器/io 不进编译器本身；std `40e6d32d…` 随字段可变性变化）；全矩阵 **PASS 2238 / FAIL 4 / ERROR 0 / SKIP 244（2486）**，4 红不变；BP 快循环 541/2/0/4；BP 单测 83/83；EP 单测 473/473；tools ALL PASSED；LSP 与示例全绿。gc-bench：churn 1.071→1.035 ms、ptrdense 10.391→10.722 ms（+3.2%）、container 0.951→0.950 ms、deepsurvive 1381→1367 ms、mixed512 20.019→19.903 ms——C 运行时未改，差异在噪声内。
    - 范围外发现（已落停放哨兵 `Tests/StdlibTest/StringLineIteratorVtableNext`，**→ F5 已修复并解封**）：`std.io.StringLineIterator` 声明了 `impl __builtin.IIterator<string>`，但类 metadata 的 interface_map 只有 `IReferenceType`，经接口类型调用 `next()` 段错误（pass2/pass3 都复现，HEAD 基线即存在）。与游标降级无关；直接调用与 for-in 正常。哨兵在矩阵跑完后加入，因此下一步矩阵的 SKIP 数会 +2。
- **F3-A · 数组元素级可变**：让 `array<mut T>` 合法（两个编译器），补测试与文档。
  - **F3-A 执行记录（2026-11-28，✅ 完成）**：
    - BP：`ArrayTypeNode` 新增 `ElementMutability`（Auto = 不可变元素视图；Mutable = `array<mut T>`）与 `ElementText`/`ElementType`；`GetArrayTypeNode(node, elementMutability)` 按 `(元素节点, 元素可变性)` 缓存，`!mut` 折成与无标记同一个节点、显示拼写逐字节不变；`GenericArguments[0]` 携带元素 flavor（F2c 的类型实参规则因此生效），`CanImplicitlyCastToWithoutMutability` 改成「结构对 flavor 不敏感」，方向交给 `TypeArgsMutabilityCompatible`（引用元素拒绝、深层值类型豁免）。数组魔法方法（`ArrayElementOf`/`__ArrayBuiltin<…>`/`at`/`set`/`fill`/`iter`/`iter_mut`/`create_array*`）全部带元素视图；`set`/`create_array` 的值槽目标向豁免 immut→mut 实参检查（主人推迟的赋值宽松）。`RuntimeFrame.ResolveArrayType` 认识 IR 元素文本里的 `mut ` 前缀；布局/GC ref-map/指令未动。
    - EP：`array_type_of` 保留元素可变性（`mut T` 的缓存键加 `mut:` 前缀，与 `serialize_bound_type_arg` 的标签一致；无标记/`!mut` 归一 Immutable），数组自身可变性仍由 use site 的 `with_mutability` 决定；`resolve_type_specifier` 的数组分支删掉「not supported yet」拒绝，`mut` 正常解析。`check_argument_types` 对数组魔法值槽（`__array_set_checked` 的 arg2、`create_array*` 的 arg1）豁免 `mut_argument_violation`（按名字前缀识别编译器生成的 callee）。审计确认 `serialize_bound_type_arg`/`type_canonical_key`/`same_generic_structure`/`spawn_type_spec_ex`/`is_iterator_type`/IR/LLVM 都无需改。
    - 用例（`Tests/ArrayTest/`，三侧 + pass1 探针全绿）：`MutableArrayElementReadView`（元素读视图可变，99/99/0）、`MutableArrayElementValueType`（值元素拷贝与写回 5/5/5/6）、`ArrayElementMutabilityIsTypeIdentity`（引用元素 `array<RFoo>`→`array<mut RFoo>` 拒绝）、`ArrayElementMutabilityValueTypeWidening`（值元素允许，7/7）、`MutableArraySetStillNeedsMutContainer`（容器规则不变）、`NestedMutableArrayElement`（`array<mut array<mut i64>>`）。删除语义作废的 `ArrayElementMutabilityRejected`。文档 `docs/{en,zh}/specifications/03_DataTypes.md` 的 Native Arrays 小节补「两条可变性轴」与赋值规则。
    - 两处测试形态适配（非规则变更）：`if (let e := a.at(0))` 的 try-bind 在两个编译器都不支持任意表达式（只支持成员访问变体），测试改用 `.at(0).some`；EP 的 try-bind 变量不可赋值，值类型「拷贝后改不动数组」改用 `let c : mut i64 = a.at(0).some; c = 42;`。
    - 验证：bootstrap 收敛（exe `23e8a49d…` 不变、lib `3a5e455f…`、std `40e6d32d…`）；全矩阵 **PASS 2252 / FAIL 4 / ERROR 0 / SKIP 246（2502）**；BP 快循环 546/2/0/4（552）；`ArrayTest` 全类 107/107；BP 单测 83/83；EP 单测 473/473；tools ALL PASSED；LSP 21/21；示例全绿；pass3 两次发射 `.ll` md5 一致。
    - 残余：F3-B 未动（`array<mut T>.iter_mut()` 仍要求可变容器视图、for-in 仍按循环变量选 `iter/iter_mut`）；EP 的 `display_name` 对 `array<mut i64>`（基元元素）仍打印 `array<i64>`（身份/序列化/mangle 正确，仅诊断文案）；BP 的数组 IR 类型串现在可能含元素 `mut ` 前缀（EP 不含），布局与 ref-map 未变；两处值槽宽松是定向豁免，将来收紧赋值时一并删；EP 上把 `array<mut RFoo>.iter()` 存进 `__builtin.IIterator<mut RFoo>` 接口变量后 `next().some.setVal` 报 `Type 'T' has no member`（泛型接口特化缺口，F3-B 邻域，未修）；嵌套值类型 widening 实测放行但未单独落测试。
- **F3-B · `iter_mut` 元素类型规则**：两个绑定器的 `iter_mut()` 调用点检查（R1）+ for 循环永远展开成 `iter()` 并对可变循环变量做值/引用检查（R2、R3）+ 标准库签名（`Vector`/`HashMap` 的 `iter_mut` 接收者、`KeyValuePair` 的 K 不可变、`MultiInput` 信号源按 `mut ISource<T>` 存）+ 数组 `iter_mut` 改成按元素类型判定 + 测试与文档（`02`/`03` 规范两棵树、AGENTS.md、接口注释）。规则全文见下。
  - **F3-B 执行记录（2026-11-28，✅ 完成）**：
    - R2：两个编译器的 for 解糖都固定 `iter()`（BP `ICodeContainer.cs` 的 for 分支、EP `SemanticBindBodies.penguin` 的 `method_name`）。
    - R3：BP 在三条分支汇合出 `elementType` 后、创建循环变量前检查：`loopVarMutable && elementType.IsMutable != Mutable && !IsValueTypeElement(elementType)` → `E_TYPE_MISMATCH`。`IsValueTypeElement` 与 EP 的 `is_value_type()` 对齐（基元含 string/char、枚举、`IsValueClassIncludingAuto` 的类；接口/数组/函数类型算引用）。EP 在 `__opt.some` 求出 `elem_type` 之后检查（新增第 7b 步），ErrorKind/TypeReferenceKind（未决泛型/错误恢复）跳过不判。
    - R1：BP 新增 `CheckIterMutCall`（成员调用解析后调用）：取被调方法函数类型的返回类型，要求 Auto 形态前缀为 `__builtin.IIterator<`，再按**最后一个类型实参**判 mut；不是 `IIterator<…>` 的返回类型跳过不判。数组魔法路径单独判元素视图（`array<mut T>` 才可 `iter_mut`），`set` 仍只要求可变容器。EP 新增 `iterator_element_type`（先取 `generic_args` 最后一个；特化 def 不携实参时回退到该 class/interface def 的 `next` 返回 `Option<E>` 的载荷）与 `check_iter_mut_call`（在 `bind_function_call` 之后挂钩；数组魔法由 `rewrite_array_member_call` 自带元素检查，不重复判）。
    - R4：`Vector.iter_mut`、`HashMap.iter_mut`、三份调度器的 `_ChanList.iter_mut`、`MultiInput.iter_mut` 接收者 → `this`；`KeyValuePair.key: mut K` → `!mut K`（`value: mut V` 跟随 V）；`MultiInput.sources` 改成 `_ChanList<mut ISource<T>>`/`_utils.List<mut ISource<T>>`（BP + 三份调度器），`try_poll_any` 的内部 `cast<mut ISource<T>>` 去掉，`iter`/`iter_mut` 返回基于 `mut ISource<T>` 的迭代器；BP 的 `__ArrayBuiltin.iter_mut(a: array<T>)` 不再要 `mut` 容器。**计划外但必要**：BP `Event.subscribers/wires` 与 `_Fanout.wires` 的元素改成 `mut`（它们的 `for (let w : mut …)` 调 `mut this` 方法，R3 会拒），`Event.subscribe` 的实参随之 `mut`。
    - 源码迁移：`EmperorPenguin/others/libpenguin-esl/{Clock,Reg,Pipe,Mem}.penguin` 与 `Examples/tinyriscv/core/RegFile.penguin` 的 `Vector<mut IReg>`/`cast<mut IReg>(this)`。
    - 用例：转绿 `ListForTest/ListForMutableLoopVarOverImmutableRefElementRejected`（三侧）；新增 9 个——`IterMutRequiresMutableElement`、`IterMutOnImmutableBindingAccepted`、`ForLoopMutableValueElementCopy`（ListForTest）、`ArrayIterMutImmutableElementRejected`、`ArrayIterMutMutableElementAccepted`（ArrayTest）、`StdHashMapIterMutImmutableValueRejected`、`StdHashMapIterMutMutableValueAccepted`、`StdHashMapPairKeyNotWritable`（Pass3）、`TwoSameNamedUntypedLoopVars`（红哨兵，见下）。更新 `ListForDirectIter`/`ListForDirectMutableElem`/`MultiInputIterateSources` 的 Description。
    - 文档：`docs/{en,zh}/specifications/02_BasicExecutionFlow.md`（for 小节改写成 R2/R3）、`03_DataTypes.md`（R1 与 MultiInput）、`CLAUDE.md:272`（AGENTS.md 是符号链接）与两棵树接口注释。
    - 验证：bootstrap 收敛（exe `23e8a49d…` 不变、lib `b45d2f0a…`、std `b223080a…`，pass4==pass5）；全矩阵 **PASS 2275 / FAIL 2 / ERROR 0 / SKIP 246（2523）**；BP 快循环 552/2/0/4（558）；BP 单测 83/83；EP 单测 473/473（黄金文本无需改）；tools ALL PASSED；LSP 21/21；示例全绿（TinyRiscv pass3 4/4）；`make docs-site` EN+ZH 构建成功；gc-bench 改前/改后差异在噪声内（最大 container +4.1%）。发射确定性不变。
    - 新红哨兵 `LetMutTest/TwoSameNamedUntypedLoopVars`：同一函数里两个同名**无类型** for 循环变量 → BP `E_TYPE_INFERENCE`。已用 10 月 23 日的发布版 `build/linux/baby_penguin` 复现，确认是既有缺陷，与停放的 `CallBeforeLaterSameNamedLocal` 同族（BP 按名字解析到后面的同名局部）。EP 的 for 解糖直接建符号、不查名字，pass2/pass3 正常。施工队在 EP 新 helper 里把第二个循环变量改名 `m2` 绕开（源码注释指向该哨兵）。
    - 无法判定的 `iter_mut` 位置（保守跳过）：BP 返回类型不是 `__builtin.IIterator<…>` 的自定义迭代器；两个编译器都已把方法取成函数值再调用（`let f = l.iter_mut; f()`）；EP 返回类型无实参且 def 找不到 `next`（或元素是 ErrorKind/TypeReferenceKind）。
    - 残余风险：R3 用**浅** `is_value_type`（显式 `IValueType` 但字段持引用的类算值类型，可变循环变量是浅拷贝，内层引用仍共享——与两个编译器既有值语义一致）；EP 回退取特化 def 的第一个 `next`（当前无重载）；BP 的隐式转迭代器分支（`IGenerator<T>`）按泛型实参判元素。

**`iter_mut` 的接收者规则——主人 2026-11-23 已决定**：

> iter_mut 取决于容器内部类型。例如 `List<mut Foo>` 无论 list 本身是否 mut 都可以调用 `iter_mut()`；但是 `List<Foo>` 不可以调用 `iter_mut`。

即：**`iter_mut()` 能否调用，由容器的元素类型决定，与容器绑定本身可不可变无关。** 元素类型是 `mut T` 才能调用。

这条规则同时关掉一个**现存的真实漏洞**（2026-11-23 在两个编译器上实测确认）：元素类型不可变的列表 `let a : _utils.List<RFoo>`（`RFoo` 是引用类型）配 `for (let x : mut RFoo in a) { x.setVal(99); }`，BabyPenguin 与 EP pass3 都编译通过并打印 `99`——循环变量被当成可变视图，经「元素不可变」的列表改掉了元素本身。原因：for 循环解糖只看循环变量可不可变就选 `iter_mut()`，而 `iter_mut()` 今天对任何元素类型都能调用。规则落地后这种情况在编译期被拒绝。（元素是值类型时没有这个问题：循环变量是副本。）

**最终规则（主人 2026-11-23/24 决定，合并版；F3-B 按此实施）**：

- **R1 · `iter_mut()` 能否调用**：由它返回的迭代器的元素类型决定——元素类型带 `mut` 才能调用，与容器绑定可不可变无关。`List<mut RFoo>`、`std.Vector<mut T>`、`array<mut T>`、`HashMap<K, mut V>` 可以；`List<RFoo>`、`HashMap<K, V>` 不可以。两个编译器的绑定器在调用点检查，报 E_TYPE_MISMATCH 并提示改用 `C<mut T>` 或 `iter()`。
  - 判定依据：`iter_mut()` 返回的迭代器类型的**最后一个类型参数**是否带 `mut`（`_ListIterator<mut RFoo>`、`KeyValuePairIterator<K, mut V>`、BP 的 `IIterator<mut T>`）。**不用接收者类型的类型参数来判**——`MultiInput<T>` 的类型参数是值类型 `T`，不是元素类型 `ISource<T>`，按接收者判会出错。迭代器类型没有类型参数时视为不可调用。
- **R2 · for 循环永远只展开成 `iter()`**，绝不隐式调用 `iter_mut()`；要用 `iter_mut()` 必须用户手写（`for (let x : mut P in list.iter_mut())`）。现有规范「mut on the let selects the mutable iterator path」作废。
- **R3 · 可变循环变量按元素类型的值/引用区分**（两个编译器的 for 循环解糖都要加这条检查，现在两处都没有）：
  - 元素类型是 `mut X`：合法。
  - 元素类型不可变且是**值类型**（基元、枚举、`IValueType` 类；两个编译器的 `is_value_type` 都把 `string` 算作值类型）：合法，循环变量是可变**副本**——等同于 `let x : mut P = list.at(0).some;`。
  - 元素类型不可变且是**引用类型**（引用类、接口、数组、函数类型）：**编译错误**，提示改用 `.iter_mut()`。
  - 对「容器表达式」和「显式迭代器表达式」（`in xs.iter()`）两条路径都要生效。
  - 为什么必须在 for 循环路径上显式检查：实测两个编译器的普通 `let x : mut T = 初值` 在初值是载荷读取或函数返回值时本来就放行 immut→mut，不显式检查的话上面那个漏洞关不上。普通 `let` 的这种宽松本轮不动（编译器自己的代码大量依赖「先提取到可变局部」的写法），但它与规范文字「引用类型不可变到可变报错」不一致，已向主人说明。
- **R4 · 标准库签名**：`iter_mut` 的接收者统一成 `this`（`std.Vector.iter_mut`、`HashMap.iter_mut` 现在是 `mut this`）。

受影响的现有代码（按新规则是刻意修改）：

- **`MultiInput` 的已注册信号源要按可变元素类型存**。现在两侧都是元素类型不可变的 `ISource<T>` 列表，`try_poll_any` 靠内部 `cast<mut ISource<T>>` 拿可变视图，BP 版（`BabyPenguin/Builtin.penguin` 的 `MultiInput.try_poll_any`）更是直接写 `for (let s : mut ISource<T> in this.sources.iter())`。两个编译器都把接口类型算作引用类型，按 R3 这个循环会被拒绝。正确写法：元素类型改成 `mut ISource<T>`（BP 的 `MultiInput.sources`；EP 三个调度器的 `MultiInput.sources`），内部强制转换随之去掉，`iter`/`iter_mut` 的返回类型改成基于 `mut ISource<T>` 的迭代器。这样 `Tests/MultiInputTest/MultiInputIterateSources.md` 的 `for (let src : mut ISource<i64> in this.inputs.iter())` 是合法的（元素类型可变），预期输出不变。调度器源码有改动，跑 `gc-bench`。
- `Tests/ListForTest/ListForDirectMutableElem.md` 的 Description 写着「可变循环变量选择 iter_mut()」，改成实际行为；测试代码与预期输出不变（`List<mut Foo>` 经 `iter()` 产出的元素本来就是 `mut Foo`）。
- `Tests/BuiltinTest/ListVectorOps.md:47`（`mut _utils.List<P>` 配 `for (let x : mut P in r)`，`P` 是值类）**不用改**——按 R3 值类型合法，输出不变。

**两个子问题——主人 2026-11-23 已答复，并重申了通用模型**：

> 再次确认行为：容器 `A<B>`，容器是否可以插入、删除、替换取决于 A 的可变性，但是 iter_mut 的前提是 B 为可变。需要注意的是如果 B 是值类型，从语义上来说哪怕 B 为可变，但是 iter_mut 仍然为拷贝，不影响容器内的元素。修改元素实际上是替换进去的，需要容器可变。
>
> 1. 让 `array<mut T>` 合法。
> 2. `HashMap<K, V>` 的 iter_mut 迭代器取决于 V，迭代时的 pair 中的 K 不可变，不允许一边迭代一边修改索引。

**通用模型（最终版）**：

| 操作 | 取决于 |
|---|---|
| 插入、删除、替换元素（结构性修改：`push`/`set`/`remove`/`fill`…） | **A 可不可变**（容器绑定/类型） |
| 能否调用 `iter_mut()` | **B 是不是可变类型**，与 A 无关 |
| `iter_mut()` 产出什么 | 引用类型元素：容器内元素的视图（B 可变时可改其内容）；**值类型元素：始终是拷贝**，改不到容器里的元素——要改就替换进去（`set`），那需要 A 可变 |

逐容器的落地：

- **`_utils.List<T>`、`std.Vector<T>`**：`iter_mut()` 在 `T` 是 `mut X` 时可调用，接收者可不可变都行；`T` 不可变时不可调用。
- **数组 `array<T>`**：**元素级可变合法化**（`array<mut T>` 成为合法类型）。`set`/`fill` 仍然要求 `mut array<…>`（替换需要 A 可变，M1 的模型不变）；`iter_mut()` 的前提从「数组引用可变」改成「元素类型可变」。两侧现有的拒绝点：EP `EmperorPenguin/src/bound/SemanticModel.penguin:1177`、BP `BabyPenguin/SemanticModel.cs:453`。注意 BP 的 `ArrayTypeNode`（`BabyPenguin/Type/ArrayType.cs`）按元素**节点**缓存、设计上不携带元素可变性，需要扩展。
- **`std.HashMap<K, V>`**：`iter_mut()` 在 `V` 是 `mut X` 时可调用；迭代产出的 pair 里 **K 不可变**。现有 `KeyValuePair` 把 `key`/`value` 都声明成了 `mut` 字段（`EmperorPenguin/std/penguin/hashmap.penguin`），与「K 不可变」不符，需要改。
- **调度器内部的 `_ChanList<T>`/`MultiInput<T>`**：`MultiInput` 的信号源列表元素类型要改成 `mut ISource<T>`（见下面「受影响的现有代码」）；`MultiInput.iter_mut()` 在那之后是合法且有意义的（返回的迭代器最后一个类型参数是 `mut ISource<T>`）。`_ChanList<T>` 自己的 `iter_mut` 只被 `MultiInput.iter_mut` 转发调用，按 R1 在 `T = mut ISource<T>` 时合法。

for 循环的规则见上面「最终规则」的 R2、R3。

**明确不在本批**（记为遗留，属功能缺口或对外接口取舍，不是可变性清理）：
- `IMutIterator<T>` 是死接口（全库零实现零使用），但写在 AGENTS.md 的标准库清单里，是对外接口，删不删由主人定；
- EP 有 8 个迭代器类没有 `impl IIterator<T>`（`_ListIterator`、`ArrayIterator`、`HashMap` 三个、`_ChanListIterator` 三个），经接口类型持有它们时 `next` 无法分派——功能缺口；
- EP 的 `IIterator` 多一个带默认实现的 `iter()`，BP 镜像没有；
- `iter()` 的返回类型参差（`Vector.iter` 返回可变迭代器，`List`/`HashMap` 返回不可变迭代器）——for-in 解糖强制把迭代器绑定成可变，所以不影响使用。

### F4 · 解锁剩余降级

依赖 F2：BP 读路径跟随接收者之后，重新审计因「BP 读视图缺口」而保留 mut 的字段。

**F4 执行记录（2026-11-28，✅ 完成）**：
- 范围：`grep "leftover 1|read-view gap"` 命中 23 处标记、19 个文件（7 处文件/类级总注 + 16 处字段级），覆盖 403 个 EP 字段。
- 结果：**降级 304 个 EP 字段 + 6 个 BP 镜像字段**（`BabyPenguin/Utils.penguin` 的 `StrMap` 六个字段，与 EP twin 对齐）。EP `src` 字段行 605→301，EP 全目录 791→487，`BabyPenguin/*.penguin` 39→33。23 处标记全部改写为真实理由，`grep` 现为 0。
- **保留 99 处**（注释已逐条改写）：
  - `SemanticModel` 60 处：4 处由 `this`（只读接收者）写入（`errors`、`users_pending_target/_file`、`type_registry` 的 mut-this 调用）；56 处是**载荷链通道**——`model` 是 `Option<SemanticModel>`（不是 `Option<mut SemanticModel>`），`model.some.<field>` 恒为不可变视图，所有经该链写入/传 mut 参数的字段必须保留 `mut`。
  - `BoundDefinition` 29 处：16 个 `pass_index` 经不可变 enum-payload 视图写（`def.function_def.pass_index = v`）；13 个注册表（class/enum/interface 的 fields/methods/vtables 等）经 `def.<variant>.<field>` 载荷视图传 mut 参数。
  - AST 8 处（整表替换/载荷视图传参）、`BoundType.generic_args` 1 处（immut-this 里 push）、`BoundCompilationUnit.definitions` 1 处（载荷链）。
- **关键实测发现（记入规则）**：`Option<T>` 的载荷视图由**类型实参**决定、与持有者的可变性无关——`Option<Holder>.some` 恒不可变（`o.some.n = 7` 两侧都拒），`Option<mut Holder>` 才可写。EP 源码里没有 `Option<mut X>`，所以载荷链上的 Auto 字段一律不可写，这是 56+13+8 处保留的共同原因。
- 同一块里同名局部（`let c: C` 后又 `let c: mut C`）会被 BP 解析到第一个（不可变）声明——与两条已知红同族；它挡着 `BoundClassDefinition.{fields,methods,interface_impls}` 三个字段的降级。
- 验证：bootstrap 收敛（exe `23e8a49d…` **与基线相同**——字段可变性是纯编译期信息、代码生成零变化；lib `f3e54ecb…` 仅 libmeta 的字段可变性标记变化；std 不变）；全矩阵 **PASS 2275 / FAIL 2 / ERROR 0 / SKIP 246（2523）**，与基线逐项一致；BP 快循环 552/2/0/4（协调者独立复跑）；BP 单测 83/83；EP 单测 473/473；tools ALL PASSED；LSP 26/26；示例与 TinyRiscv 全绿。`git diff` 的 310 个非注释行逐行核对：全部只差一个 `mut `，无任何其它代码变更。
- 后续可解锁（本轮没做，均需代码改写或类型语义变更）：16 个 `pass_index`（`set_pass_index` 先把载荷提取到 mut 局部再写）；`SemanticModel`/`BoundCompilationUnit` 的载荷链字段（把 `model` 声明成 `Option<mut SemanticModel>`）；3 个 class 注册表字段（等 BP 同名局部缺陷修复）。


### F5 · 三个停放哨兵收尾（✅ 2026-11-28 完成）

- `Tests/TypeTest/CharGlobalInitializer`：root cause 是 char 的 **IR 类型名就是字符串 `"char"`**（`IRGenerator.penguin`），LLVM 里映射成 `i32`，但 `LLVMGlobals.penguin` 的静态全局发射只认 `is_int_type`/`is_float_type`/`is_bool_type`/string/ptr，`"char"` 全部不匹配 → `zeroinitializer`。补 `gv.ir_type == "char"` 分支直接发码点（char 字面量在绑定阶段已变成 `"65"` 文本）；**没有**改 `is_int_type`（它还驱动算术发射，char 不是整数）。
- `Tests/TypeTest/UnsignedToFloatConversion`：`BoundTypeRegistry.can_widen_primitive` 的 U8/U16/U32/U64 四个 arm 各补 `F32`/`F64` 目标，与 BP 的 `implicitlyCastOrders` 对齐；LLVM 层 `coerce_numeric` 本来就会按无符号源发 `uitofp`。显式 `cast<f64>(u)` 本来就通。u64→f32/f64 的精度损失是既有行为。
- `Tests/StdlibTest/StringLineIteratorVtableNext`：根因比哨兵描述更深，是**通用缺陷**——`IfaceLayoutPass.find_matching_ast_child`（`SemanticIfaceLayout.penguin`）的 AST↔Bound 子节点匹配漏了 `namespace_def` 分支（ResolveTypes 与 BindBodies 都有），于是 `build_vtables_for_def` 的命名空间递归只下潜一层，**所有嵌套命名空间里的 class/enum/interface** 在 pass 6 第一阶段拿不到接口 vtable。`std.io` 正好是 `namespace std { namespace io { ... } }` 两层；旧 metadata 里的 `IReferenceType` 是阶段二从接口自身 impl 合并来的，唯独缺 `IIterator<string>` 槽，接口调用踩空 → 段错误。补上 namespace 分支（按名字匹配，与另外两个 pass 同款）。
- 新增 `Tests/NamespaceTest/NestedNamespaceInterfaceDispatch`（两层命名空间 + 自定义接口派发，Pass2/Pass3）钉住第 3 条的通用根因。三个哨兵全部删 `## Skip` 解封并改写 Description。
- 验证：bootstrap 收敛（exe `4dd8de5a…`、lib `101760da…`、std `6b254f38…`，pass4==pass5；std 因 io 的 vtable 变化）；全矩阵 **PASS 2285 / FAIL 2 / ERROR 0 / SKIP 238（2525）**——解封不增加总组合数（SKIP 本来就计入），新增的 NamespaceTest 贡献 +2 组合；两红不变；BP 快循环 554/2/0/2（558）；BP 单测 83/83；EP 单测 473/473（无黄金文本需要改）；tools ALL PASSED；LSP 26/26；示例 10/10。
- 残余：`build/win` 交叉产物仍是旧的（需要时 `make publish`）；嵌套命名空间同名块的配对按名字（与 ResolveTypes/BindBodies 同款既有约定）。

### F6 · BP 名字解析/声明顺序修复（✅ 2026-11-28，主人指示）

- 背景：F3-B 结束时全矩阵还剩两条 BP 红（`BasicTest/CallBeforeLaterSameNamedLocal`、`LetMutTest/TwoSameNamedUntypedLoopVars`），都是 BP 名字解析家族。主人 2026-11-28 指示先修掉。
- 根因：
  1. pass 03 在绑函数体**之前**就把块里所有局部登记进 `Symbols`，`ResolveShortSymbol` / `FindClosestVisibleSymbol` 只按 `(OriginName, DeclaringScopeId)` 选最近者，不看引用点与声明点的先后 → 后面的同名局部反向遮蔽前面的自由函数/外层变量。
  2. 无类型 for 循环变量按**名字**解析，两个同名循环共享/抢符号。
  3. `AddVariableSymbol` 的查重探针默认 `requireSymbolTypeInferred: true`，遇到尚未推断的无类型循环变量直接抛 `E_TYPE_INFERENCE`（`TwoSameNamedUntypedLoopVars` 的第一个实际失败点）。
  4. `ResolveExpressionType` 的函数调用分支对非函数 callee 直接 `GenericArguments.First()` → 崩溃（`CallNonFunctionLocalCrash` 的 BP 侧）。
- 修复（4 个文件，154+/29−）：
  1. `SemanticModel.ResolveShortSymbol` 新增 `SourceLocation? referenceLocation`（递归透传）；`IsDeclaredAfterReference` 跳过「同文件、声明严格晚于引用点」的局部（类成员/参数/全局 `DeclaringScopeId == 0`、temp、不同文件、缺位置一律不过滤）；`FindClosestVisibleSymbol` 在同一 scope 的多个同名局部中选**声明更晚且不晚于引用点**的那个（顺序遮蔽）。
  2. `ICodeContainer.FindForLoopVariableSymbol` 按 `VariableSymbol.Declaration` **对象身份**找循环变量符号（无类型/有类型都适用），找不到才回退名字解析。
  3. `for (let m in m)`：绑定迭代表达式（含合成的 `<expr>.iter()`，统一走 `CompileIterableExpression`）时把循环变量放进 `InitializingVariables` 排除窗口，内层变量对迭代表达式不可见，与 EP 一致。
  4. 非函数 callee → `E_CALL_NOT_FUNCTION`，不再崩溃。
  5. `ISymbolContainer.AddVariableSymbol` 的查重探针与 `06_SyntaxRewriting` 的 best-effort 探测改为 `requireSymbolTypeInferred: false`。
- 边界探针（BP 实测，EP pass3 对照一致）：同名参数 + 后声明局部、嵌套块引用外层后声明局部（`E_RESOLVE_SYMBOL`）、遮蔽后调用（`E_CALL_NOT_FUNCTION`）、两个同名类型化循环变量、同块同名 `let`（后者胜出）、`for (let mut m in ...)`、全局 vs 后声明局部、嵌套块遮蔽、声明前赋值/成员赋值（`E_RESOLVE_SYMBOL`）。
- 验证：两条目标测试三侧全绿；全矩阵 **PASS 2287 / FAIL 0 / ERROR 0 / SKIP 238（2525）**；BP 快循环 **556/0/0/2（558）**；bootstrap 收敛且 EP 产物 md5 与改动前完全一致（exe `4dd8de5a…`、lib `101760da…`、std `6b254f38…`）——BP 改动不影响自举产物；BP 单测 83/83；EP 单测 473/473；tools ALL PASSED；LSP/示例全绿。
- 已知遗留（未修，均超出本次范围）：BP lambda 捕获无类型 for 循环变量仍失败（闭包类在 pass 6 按当时未推断的 `TypeInfo` 合成字段，EP 可编译）；`CallNonFunctionLocalCrash` 保持停放（EP 侧仍报 `E_INTERNAL`，需两侧一起改成 `E_CALL_NOT_FUNCTION` 才能解封）。

### F7 · 赋值处 immut→mut 统一收紧（✅ 2026-11-28 完成，主人指示）

- **规则**：所有存值位置（`let` 初始化、赋值语句、字段写入、全局变量初始值、类字段初始值、`match` 绑定、`return` 与代码块尾表达式、数组魔法值槽 `array<mut T>.set` / `create_array<mut T>`）统一拒绝「显式不可变的引用视图 → `mut T` 槽位」，错误码 `E_MUTABILITY`；深层值类型（基元、深层枚举、深层值类）豁免（副本碰不到共享对象）；Auto 放行；丢弃可变性放行；显式 `cast<mut T>` 是逃生口。参数与枚举载荷沿用 F2d/F2d-b。
- **实现**：
  - BP：`CheckAssignmentMutability` 的源判定从「符号可变性」改成「类型视图」（`SourceViewMutability`，成员读取且成员为 Auto 时按 base 的视图取）；深层值类型改用 `TypeStructure.IsDeepValueType`，深层值类的 `ICopy.copy` 路径保留；新增 `CheckStoreMutability`（`AddExpression` 的 targetSymbol 路径，覆盖 let/字段/全局/match/break 值）与 `CheckReturnMutability`（`return` + 尾表达式）；删除 F3-A 的两处数组值槽豁免；`ResolveSpawnAsyncExpressionType` 的 `async f()` 结果类型改成 `mut IFuture<T>`（与 EP 对齐，新建的 future 归调用方）。
  - EP：`SemanticModel.store_mutability_violation` + `report_store_mutability_error`，在 `check_store_type` 末尾统一检查（let_init/global_init/field_init/assignment/return_value；参数 site 跳过，F2d 已有检查）；删除两段旧的、按绑定可变性的局部检查与 `is_array_magic_value_slot`。
- **迁移（第一版，已被文末「风格返工」的最终形态取代）**：`SourceLocation.mutable_copy() -> mut SourceLocation`（新建独立拷贝，**238 处** `.location = …` 改为值语义拷贝，最终保留）；逐处 `cast<mut …>` 约 **790 行**（最终被类型级声明替换，见文末）；生产者返回类型改 `mut` 2 处（BP `_after` extern、`async f()` 表达式）；`!mut` 只读字段 **14 行**（`Box.value`、三份 `_ChanNode.value`、`_VectorIterator.vector`、`MapIterator.f`、`FilterIterator.pred`、hashmap 三个迭代器的 `occupied/keys/values`、`LibMetaSerializer.files`、spawn ctx `__fn`）；`KeyValuePair.value` 改为跟随类型参数 `V`；BP `Builtin.penguin` 2 处。
- **违规清零**：BP 编 EP pass1 源集 885 → 0（临时 `PENGUIN_MUT_DIAG=1` 诊断扫描，迁移完成后已删除）；EP 自编译 unit B 3 → 主单元 110 → 18 → 2 → 0；矩阵首轮 pass2/pass3 22 处（11 个测试）→ 0；全矩阵首轮 2 处（async 间接 spawn）→ 0。
- **迁移中暴露并修掉的发射器 bug**（基线编译器编不了含这些形状的新源码）：
  1. `LLVMInstructions.emit_cast` 对聚合类型（`%enum./%class./%struct.`）的同型身份 cast 会发 `add <agg> 0, x`（非法 IR）→ 改为 coerce→store/别名；迁移期用「旧 pass3 → pass2fix → 迁移树」两阶段 bootstrap 绕开。
  2. 同一函数里 `to_type == "void"` 的 cast 直接跳过（`add void 0` 非法 IR，void 事件泛型实例化触发）。
  3. BP 生成器合成的 `cast<IGenerator<T>>` 镜像声明按返回值可变性补 `mut`。
  4. EP spawn ctx 的 `__fn` 改为只读字段 + 构造器捕获（删除构造后赋值）。
- **测试**：新增 11 个 `Tests/MutabilityTest/*.md`（不可变变量/成员读/调用结果 → mut 槽拒绝，可变成员/可变调用结果接受，深层值类型接受，return 拒绝，数组 set/create 拒绝 + 值类型数组接受，赋值语句形式）；迁移 19 个既有测试（不改预期输出），包括 `MutableArrayElementReadView`、`Yield{Break,Iterate,ReturnValue}`、LinkedList×2、`LetMutInferredLiftsImmutableReturn`、`ICopyExplicitCopyMethod`、`CopyTest`、`LibMetaDeclOnly`、`FunValueAcrossLibField`、`GcNoStackCoverWriteChain`、`GenericClassNestedArg`、`MetaMangleNestedArgCollision`、`MtGcHardCap×3`，以及 BP/EP 单测里的两处测试源码。
- **文档**：`docs/{en,zh}/specifications/03_DataTypes.md` 的执行状态改为「in force / 已执行」，列表写明覆盖的存储位置与深层值类型豁免；教程 `TypesAndTemplates.md` 两棵树改成「反方向被拒绝（深层值类型豁免）」；数组值槽段落同步。`make docs-site` EN/ZH 构建成功。
- **验证**：bootstrap 收敛（exe `c5614d8d…`、lib `82a3c49c…`、std `f7d9e536…`，pass4==pass5）；全矩阵 **PASS 2320 / FAIL 0 / ERROR 0 / SKIP 238（2558）**；BP 快循环 567/0/0/2（569）；BP 单测 83/83；EP 单测 473/473；tools ALL PASSED；LSP 21/21；Examples（simple_sql / edgedetect / tinyriscv）全绿。协调者在清理诊断代码与重命名注释后重跑 bootstrap + BP 快循环 + 新用例，结果一致。
- **语义歧义（记录，未在本轮改规则）**：
  1. **函数类型的 `mut` 前缀在类型解析中被丢弃**（`resolve_type_specifier` 的 function-type 分支未应用 mutability），所以 `mut fun<...>` 槽位无法被函数值填充，`cast<mut fun<...>>` 也不产生可变视图。修它会连带让 F2d 对 `map(lambda)` 变严（lambda 不可变），风险过大已回退；`FunValueAcrossLibField` 改为「构造器传 lambda + `!mut` 字段」。**后续可单独决定是否让函数类型保留 mut 前缀。**
  2. **裸类型参数上的 `!mut`（`value: !mut T`）在特化时丢前缀**，接口实参回来仍是 Auto 视图；已改用「字段 `T` + 构造器 `cast<mut T>`」绕过。
  3. **`let mut x = <不可变引用>` 现在被拒**（旧 `LetMutInferredLiftsImmutableReturn` 钉的「无条件提升」语义作废）；这是规则的直接结果，测试已加 `cast` 迁移。
- **残余风险（最终形态）**：F7 新增的 `cast<mut …>` 已清零（见文末返工记录）；生成器/async 合成类型的可变性变化改变了 mangle 与产物 md5（正常，已收敛）；外部依赖旧 `.penguin-lib` 的消费者需重新构建。函数类型的 `mut` 前缀与裸类型参数上的 `!mut` 两个语义歧义见下。

**F7 风格返工（主人 2026-11-28 指示）**：第一版迁移用逐处 `cast<mut …>` 满足检查（约 790 行），主人明确「无论如何强制用 cast 转换可变性不是一个好的写法」，并指定 `emitter` 这类回引应改成 `Option<mut LLVMEmitter>`。返工方向：
- `Option` 回引字段（`emitter`/`model`/`owner`/`current_unit`/`meta_engine`/`global_index` 等）把类型实参改成 `mut`（字段自身按写点决定 `mut` 还是 `!mut`），删除 `.some` 读取处的 cast；构造器参数与构造点随之调整。
- `BoundDefinition`/`BoundExpression`/`BoundStatement`/`BoundSymbol`/`Expression`/`Definition` 等枚举里表示共享可变对象的载荷声明 `mut X`，删除载荷读取处的 cast；构造点按 F2d-b 传可变视图。
- 生产者返回共享可变对象的 helper 返回类型改 `mut T`，删除调用点 cast。
- 保留 `SourceLocation.mutable_copy()`（返回新对象的可变拷贝，不是 cast）、`!mut` 只读字段、检查实现、测试与文档。
- 验收口径：F7 新增的 `cast<mut …>` 清零（无类型级写法的极少位置逐条说明理由）；bootstrap/全矩阵/单测/tools/LSP/示例全部重跑。**返工完成后更新本节记录与最终数字。**

**F7 风格返工 — 最终形态（2026-11-28/29，✅ 完成）**：
- 主人指示：「应该修改为 Option<mut LLVMEmitter>。无论如何强制用 cast 转换可变性不是一个好的写法。」协调者选定 **L2**（不改语言规则；plain `let` 仍得到不可变视图），用声明级类型解决。
- **类别 1（Option 回引，338 处 cast 清零）**：`emitter`（10 个 LLVM 协作类）→ `!mut Option<mut LLVMEmitter>`；`model`（14 个 pass 类）→ `!mut Option<mut SemanticModel>`；`owner`（13 个子 pass）→ `!mut Option<mut BindExpressionsPass/MonomorphizePass>`；`current_unit`/`last_model`/`last_unit`/`owner_model`/`last_result` 按写点用 `mut Option<mut X>`。声明级连锁：`SemanticModel.bind`、`EmperorPenguinCompiler.compile/compile_sources` → `-> mut BoundCompilationUnit`；`LLVMEmitter.lower(unit: mut …)`、`LLVMCompiler.build_ll(result: mut …)`。
- **类别 2/3（461 处 cast 清零）**：
  - `_utils` 的取值生产者改成返回 `mut Option<T>`（EP/BP 双侧镜像：`List.at/pop`、`StrMap.get_opt`），46 处「返回进 `-> mut Option<…>`」的局部显式标注 `mut Option<…>`。
  - 迭代器适配器（`reduce`/`all`/`any`/`into` × core_builtin 的三个迭代器类 + vector）：改成 `while (true) { let v = this.next(); if (v.is_none()) { break; } … }` 的循环形态，不再需要可变 Option 局部；`IIterator.next` 与 `_utils._ListIterator.next` 最终保持 `Option<T>`，与 BP 镜像一致（中途试过改成 `mut Option<T>`，因 BP 的 impl 查找缺陷与镜像一致性回退）。
  - `BoundScope` 重构：`parent: mut Option<mut BoundScope>`、`children/symbols: List<mut BoundScope/BoundSymbol>`、`lookup_symbol*` 返回 `mut Option<mut BoundSymbol>`。
  - 共享可变引用字段声明成始终可变视图：`BoundType.type_definition`、`BoundVTableSlot.interface/implementation_method`、`BoundMetaFunctionDefinition`/`MetaFunctionDefinition.return_type/body`、`MatchExpression.arms: List<mut MatchArm>`。
  - 只读函数去掉多余 `mut` 形参（`serialize_bound_type`、`_is_template_args_of`、`compile_meta_function`、`BoundTypeRegistry` 的判定/比较/深值检查家族、`BoundType.is_same_type` 等）——这是单测暴露的一类「过度 mut」。
  - 返回类型按需去掉不必要的顶层 `mut`（`chain_root_base`/`replay_find_ast_def`/`resolve_enum_payload_target_sym`）。
  - 最后残留的真实 cast（dynlib `make_fun_skeleton`、ExprCall `current_unit.some/function_sym`、IncrementalSession `FileSnapshot`、MetaRewrite `user_inputs`）全部靠声明修复后删除。
- **cast 统计**：tracked `.penguin` 的 `cast<mut` 从基线 **285 → 255（净 -30）**；`git diff` 新增行里只剩 **4 处例外 cast + 1 行解释注释**。剩余 255 处全部是 F7 之前就存在的 stdlib/scheduler/ESL 写法（其中 34 处随本轮类型级改动变得多余，已顺手删除）。
- **4 处已知例外（受编译器根因限制，非风格选择）**：
  1. 三份调度器的 `_ChanNode.new`：`this.value = cast<mut T>(value)`。队列/链表节点要同时支持「可变元素」与「不可变元素」两种实例化：`value: T` + 普通赋值在可变实例化下被存储规则拒绝，`value: !mut T` 会让 `mut X` 实例化的 `at()` 无法构造 `Option<mut X>.some(…)`，`value: mut T`/`enqueue(v: mut T)` 会把 mut 要求推给传 Auto/不可变载荷的调用方。根因是「泛型字段的构造器写入视图」与读取视图规则不一致，需单独修。
  2. `KeyValuePair.new`：`this.value = cast<mut V>(value)`。递归枚举（`enum E { ea; child: HashMap<string, E>; }`）+ `m.iter()` 时，monomorphizer 对进行中的递归特化把类型实参的视图回成 Immutable；根因在 monomorphizer，需单独修。
- **`PENGUIN_MUT_DIAG` 诊断分支已全部删除**（BP 的 assign/store/return/arg 四处），默认检查路径单独验证。
- 验证（最终树）：bootstrap 收敛（exe `e5aa2c56…`、lib `af73fc8d…`、std `6e154ce5…`，pass4==pass5）；全矩阵 **PASS 2320 / FAIL 0 / ERROR 0 / SKIP 238（2558）**；BP 快循环 567/0/0/2；BP 单测 83/83；EP 单测 473/473；release/LSP/tools 重建通过、tools-test ALL PASSED、LspTest 21/21；示例 simple_sql/edgedetect/tinyriscv 全绿；docs-site EN+ZH 构建成功。
- 过程中记录的坑：Pass1 工程不含 `std/penguin/dynlib.penguin`，两处违规在 pass2 才暴露（`LibMetaInjectEntry.json` 改只读字段 + 显式构造、`symbols` 局部去 mut）；单测直接调 EP API 时暴露「只读形参要求 mut」的一类过度约束，已统一降为 Auto。
