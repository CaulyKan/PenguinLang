# Meta 编译引擎重构方案（功能正确优先 → 结构清晰 → 性能）

日期：2026-12-03
状态：待审批
取代：本方案取代 `.agents/plans/meta-call-dynlib.md` 的分阶段安排（那份是"在旧结构上打补丁"的路线；动态库加载功能完整并入本方案的 R3/R4，不再单独推进）

---

## 0. 重构目标与优先级

按主人指定的顺序决策：

1. **功能正确优先**：任何一步都不得改变现有 `#fun` / `#template` / `#specializing` / `#class` / `#define` 程序的可观察行为；在此基础上修掉已知的正确性隐患，并交付"元编程调用动态库"。
2. **代码结构清晰其次**：把 1,962 行的 `MetaEngine` 上帝类按职责拆分，建立清晰的分层与数据流。
3. **性能再次**：性能优化只有在"不损害前两条"时才做；需要牺牲结构换取性能的点（如跨模块 JIT 拆分）明确列为不做或后置。

### 非目标（明确不做）

- **不拆分 unit B 为"常驻底座 + 按函数小模块"**：现有注释（`MetaHost.penguin:38-39`）明确记录跨模块 ORC 解析有段错误历史。要让它可靠需要重做 GC 根与类型元数据的跨模块协议，属于高风险项，本次重构只在结构上为它**预留接口**（见 §2.4），不实施。
- **不改 `#fun` 的语言语义**（参数种类、拼接规则、`#define` 文件作用域等）。
- **不动 BabyPenguin（C# 参考实现）的语义**，只同步 `Builtin.penguin` 的外部函数声明镜像。

---

## 1. 现状问题清单

### 1.1 正确性问题（必须在重构中修复）

| # | 问题 | 位置 | 后果 |
|---|---|---|---|
| C1 | **全局结果通道被嵌套调用覆盖** | `MetaHost.penguin:248-254, 352-354, 261-282` | `active_type_result` / `active_string_result` / `active_double_result` / `active_ast_result` / `pending_specialize_*` 是进程级单槽。JIT 代码里执行的 `#fun A` 若回调宿主（如 `penguin_meta_specialize` → `ensure_specialized_type` → 触发另一个 `#specializing` 门控 → 执行 `#fun B`），`B` 的返回会覆盖 `A` 尚未被宿主读取的返回槽。目前没炸是因为编译器自身没有这种嵌套形态，属于潜伏缺陷。 |
| C2 | **重入保护按名字而非身份** | `MetaEngine.penguin:801-807` | `compiling_meta_names` 用 `bmf.name` 判重：`std.foo` 与用户顶层 `foo` 都叫 `foo`，一个在编译时另一个会被误判为"正在编译"而静默返回 0（门控误判为 false）。 |
| C3 | **unit B 重入时宿主上下文被冲掉后靠手工恢复** | `MetaEngine.penguin:632-643` | unit B 的嵌套 `SemanticModel.seed_meta_engine` 会执行 `penguin_meta_set_active` / `penguin_meta_set_active_model`，`compile_meta_function` 末尾必须记得恢复 `active_meta` / `active_model`；漏一处（或 unit B 编译中途有 JIT 回调）宿主桥就会连到错误的对象上。 |
| C4 | **unit B 模块的全局变量从不初始化、不登记 GC 根** | `LLVMEmitter.penguin:849-950`（只有 `@main` 做）、`MetaEngine.penguin:609-624` | 历史缺口 F8（`gc-generational-precise.md`）。unit B 里带字符串/引用初值的全局变量是零值，引用型全局不在 GC 根集合里，JIT 代码持有的引用可能在 GC 后悬空。接动态库后此问题会被放大（库全局变量必须由消费方初始化）。 |
| C5 | **`uniquename.penguin` 的对象参数在 JIT 中段错误，被整体禁用** | `MetaEngine.penguin:557-564` | `#specializing` 注入的 `IUniqueMangleName` 实现与活动对象跨模块交互时崩溃（哨兵 `MetaMangleObjectListArg`）。根因是"注入 impl 的方法体在 JIT 模块里重新编译了一份，而对象是宿主的"——与动态库场景是同一类问题，本方案的"统一寻址"设计一并覆盖。 |
| C6 | **`#fun` 内元调用改写只覆盖部分 AST 节点** | `MetaEngine.penguin:1457-1885` | `rewrite_meta_calls_in_expr` / `_in_stmt` 是手写的 AST 遍历，新增表达式/语句种类时容易漏（`MetaUnaryNotInFunBody` 哨兵即此类）。重构时改为复用统一的 AST 访问器。 |

### 1.2 结构问题

| # | 问题 | 位置 |
|---|---|---|
| S1 | `MetaEngine` 1,962 行，混合 7 类职责（见 §2.1） | `src/meta/MetaEngine.penguin` |
| S2 | 调用桩 LLVM IR 用字符串手拼，参数编组 / 返回通道逻辑硬编码在 210 行的方法里 | `MetaEngine.penguin:794-1004` |
| S3 | `MetaHost.penguin` 是一堆自由函数 + 5 个模块级全局变量，宿主桥接面没有单一出处（`meta_extern_decls()` 的字符串必须与之手工保持同步） | `MetaHost.penguin`、`MetaEngine.penguin:134-179` |
| S4 | 6 个 `call_meta_function_*` 入口中 5 个无调用者（死代码，`i64_0` 仅被 `call_meta_function_stub` 间接使用的是 C 跳板而非这些方法） | `MetaEngine.penguin:660-782` |
| S5 | 5 套平行令牌注册表（type/string/double/object/ast），各自 `List` + 线性查找 | `MetaEngine.penguin:57-88, 1292-1455` |
| S6 | unit B 的输入组装、编译、JIT 加载、查找全在一个 250 行方法里 | `MetaEngine.penguin:394-645` |
| S7 | 逻辑放在 `src/meta/` 却依赖 `src/bound/`、`src/ir/`、`src/llvm/` 全层，且 `SemanticMetaRewrite.penguin`（1,334 行）把"预处理"和"元引擎种子/缓存"耦在一起 | `src/meta/`、`src/bound/SemanticMetaRewrite.penguin` |

### 1.3 性能问题（第三优先级，仅在顺手且不损结构时处理）

| # | 问题 | 实测 |
|---|---|---|
| P1 | 编译 `f1` 时已把所有其他 `#fun` 一并编进 JIT，却只登记了 `f1` 的地址；调 `f2` 时整模块重编 | 3 个 1 行 `#fun` = 4 遍完整 unit B，8,590 ms（每个额外 `#fun` +1.6 s） |
| P2 | unit B 产出的 1,189 个函数里 1,169 个（98.3%）在宿主进程已有编译好的机器码，但弱定义仍被 ORC 全量重编 | 首次 JIT 1,803 ms |
| P3 | 默认 `--enable-std` 下，`json.penguin` 的 `#specializing __builtin.Option<T>` 门控让 Hello World 也跑一次 unit B | Hello World 248 ms → 3,721 ms |
| P4 | 每次都重新解析 7,767 行底座源码（注释仍写"约 4271 行"，已过时） | 131 ms/次 |

---

## 2. 目标架构

### 2.1 模块划分

把 `src/meta/` 重组为职责单一的文件（全部留在 `emperor` 命名空间，沿用现有"每个 pass 一个协作类 + `run()` 入口"的惯例）：

```
src/meta/
  MetaTypes.penguin        ← 纯数据：MetaValue（统一值/令牌模型）、MetaArgKind、MetaCallSite、MetaLibRef
  MetaHostBridge.penguin   ← 宿主桥接面（唯一出处）：对外 extern 声明 + 对内 responder + 上下文栈
                             （取代 MetaHost.penguin）
  MetaSession.penguin      ← 编译会话上下文：拥有 JIT 句柄、已编译函数表、令牌注册表、
                             已初始化库集合；取代散落的模块级全局（active_meta / active_model / *_result）
  MetaFunSynth.penguin     ← #fun → 普通 FunctionDefinition 的合成（参数/返回类型替换、命名空间包裹、转发器）
  MetaBodyRewrite.penguin  ← #fun 体内的元调用改写（#defined/#define/#typeof/#compiler()/#error…）
  MetaUnitBuilder.penguin  ← unit B 输入组装（底座去重、lib 源/decl 槽位、meta-src、externs、#class）
  MetaCallerStub.penguin   ← 调用桩 IR 生成（参数编组 + 返回值取回），结构化的 IR 构造而非字符串拼接
  MetaEngine.penguin       ← 薄编排层：compile → load → run 三步，持有上述协作类
  meta_runtime.penguin     ← 不变（#compiler() 门面，仅 unit B 使用）
  MetaConfigStub.penguin   ← 不变
```

`SemanticMetaRewrite.penguin` 拆为两个文件：
- `SemanticMetaRewrite.penguin`：只保留预处理（`#if`/`#while`/`#define` 拼接、`#fun`/`#class` 收集、`#specializing` 合成）。
- `SemanticMetaSeed.penguin`：元引擎种子与指纹（`seed_meta_engine` / `compute_meta_seed_fingerprint` / 缓存采用）。

> 所有新增 `src/meta/*.penguin`、`src/bound/*.penguin` 文件必须同步登记到 `EmperorPenguinPass1.penguins`、`EmperorPenguinPass2.penguins`、`EmperorPenguinLib.penguins`（涉及 bound 层时）、`MagellanicPenguin/LspServer/LspServerWin.penguins`、`EmperorPenguin/tools/PenguinToolsWin.penguins`。`EmperorPenguin.Tests/BatchCompiler.cs` 按目录通配加载 `MetaDir`，无需改动。

### 2.2 统一值模型（修 C1、S5）

用**一个** `MetaValue` 枚举 + **一个**注册表取代 5 套平行表：

```penguin
enum MetaValue {
    int(i64)          // i8..u64 统一以 i64 承载，桩生成时按 #fun 形参声明收窄
    bool(bool)
    double(f64)
    string(string)
    type(mut BoundType)      // 直接持有引用，不再经 token→u64→查表
    ast(mut Expression)
    definition(mut Definition)
    definition_group(_utils.List<mut Definition>)
    object(__builtin.IReferenceType)
    none
}
```

- 注册表 `MetaRegistry`：`List<MetaValue>`（1 基句柄）+ 每种查找的线性扫描（沿用编译器惯例，不在核心引入 hashmap）。对象类值由该列表作为 GC 根精确保活（即现有 `object_values` 的做法，推广到全部种类）。
- 调用桩里"令牌 → 活对象"的桥接只剩**一个** responder：`penguin_meta_get_value(handle: i64) -> ptr`（按调用点的静态种类取对应载荷），取代 `get_type` / `get_string_value` / `get_double_value` / `get_object` / `get_ast_expression` 五个。

### 2.3 宿主桥接与上下文栈（修 C1、C3、S3）

**桥接面单一出处**：`MetaHostBridge` 用一张表描述全部宿主回调——

```penguin
class MetaHostFn { name: string; sig: string; }   // sig 为 PenguinLang 声明文本
fun meta_host_table() -> _utils.List<MetaHostFn>
fun meta_extern_decls() -> string                 // 由表生成 <meta_externs> 源文本
```

新增/修改回调只改表 + 对应 responder，`<meta_externs>` 声明自动跟随，消除手工同步。

**上下文栈取代全局单槽**：

```penguin
class MetaHostContext {
    session: mut MetaSession;     // 当前编译会话（拥有 JIT 与注册表）
    model: mut SemanticModel;     // 发起调用的 unit A 模型（诊断、ensure_specialized_type 回达）
    option_file: string;          // #define 视图键（#fun 定义文件）
}
// MetaHostBridge 内：调用前 push，调用后 pop；responder 永远读栈顶。
```

- **返回值不再走全局槽**：调用桩对引用类返回值（type/string/object/ast/definition）直接调 `penguin_meta_register_value(ptr, kind) -> i64`，把返回的引用**当场登记进注册表并返回句柄**；宿主拿到句柄后从注册表取值。这复用了现有"对象返回"已验证的路径（`MetaEngine.penguin:953-974`），并推广到 type/string/ast。`active_*_result` 四个全局全部删除，嵌套调用天然安全。
- **`penguin_meta_specialize` 的参数侧信道**（`pending_specialize_name/args`）同理改为入栈：合成 `_template_X` 桩把参数句柄直接作为函数实参传入（见 §2.5），不再依赖全局。
- unit B 嵌套编译不再碰宿主上下文：`MetaEngine.compile_meta_function` 在调用嵌套编译器前 `push` 一个"unit B 自己的空上下文"，结束后 `pop`，宿主上下文自动恢复——取代 `MetaEngine.penguin:632-643` 的手工恢复，C3 消除。

### 2.4 MetaSession：编译会话（修 C2、S4、S6）

```penguin
class MetaSession {
    jit_ctx: mut u64
    registry: mut MetaRegistry
    compiled: _utils.List<string>       // 已 JIT 的 #fun 的 **full_name**（带命名空间限定，非裸名）
    compiled_ptrs: _utils.List<u64>
    stubs: _utils.List<string>          // "<full_name>:<arg handles…>" → ptr
    compiling: _utils.List<string>      // 重入保护栈，同样用 full_name（修 C2）
    libs: _utils.List<MetaLibRef>       // 本会话已加载的动态库及其初始化状态（见 §3）
}
```

- 对外**唯一**调用入口：`MetaEngine.call(bmf, args: _utils.List<MetaValue>) -> MetaValue`。删除 5 个无调用者的 `call_meta_function_*`（S4）。7 个现有调用点（`SemanticBindMetaCalls.penguin` ×5、`SemanticResolveTypes.penguin`、`SemanticMonomorphizeSpecializing.penguin`）在 R1 内一次性迁移。
- `compile_meta_function` 拆成三步各一个方法：`build_unit_b_inputs()`（MetaUnitBuilder）→ `compile_and_jit()` → `register_symbols()`。每步有明确的前后条件。

### 2.5 调用桩（修 S2）

`MetaCallerStub` 用结构化方式构造 IR：

```penguin
class StubSpec {
    callee: string                    // LLVM 符号名
    params: _utils.List<StubParam>    // 每个：llvm_type + 取值方式（常量 i64 / 句柄取引用 / 句柄取 double）
    ret: StubRet                      // 直接 i64/i8/double | 引用返回（登记后返回句柄）
}
fun emit_stub_ir(spec: StubSpec, name: string) -> string
```

- 参数类型映射与返回处理各成一个纯函数（`llvm_type_for_param` / `emit_return`），有对应的单元测试。
- `_template_X` 合成桩与 `__specializing_*` 包装器也走同一个 `StubSpec` 生成（现在它们各自手拼）。

### 2.6 unit B 的全局变量：统一寻址与初始化（修 C4、C5，并为动态库铺路）

**原则：凡是在 unit B 之外已有定义的符号，unit B 只声明不定义。**

1. **来源标注**：`BoundGlobalVariableDefinition` 与 `IRGlobalVariable` 增加 `origin: MetaLibRef`（空 = 本地定义）。填充点：`BuildScopesPass`（`is_lib` 源区间）、`LibMetaInjector`（libmeta 注入的 `"global"` 条目）。
2. **发射**：`LLVMEmitter` 增加 `is_jit_module: bool`。为真时：
   - 库来源的全局变量发射为 `@name = external global <type>`（JIT 解析到动态库里的唯一地址）；
   - 不发射 `@main`，改为发射一个 `define i64 @__penguin_module_init()`：登记 GC 根、写字符串字面量初值、按模块顺序调用 `<init>` 函数，返回 0（复用现有 `penguin_jit_call_i64_0` 跳板，不新增 C 接口）。
3. **只初始化一次**：`MetaSession.libs` 记录每个库的初始化状态。库加载接口返回"宿主已加载 / 新加载"（见 §3），宿主已加载的库（如编译器自身依赖的 `libemperorpenguin-std`）**永不重新初始化**，否则会冲掉编译器自己的运行状态。
4. **本地全局**（`--meta-src` 里定义的）：`__penguin_module_init` 在该会话首次 JIT 加载后调用一次。这同时闭合 F8。
5. **C5 的处理**：`uniquename.penguin` 段错误的根因是"注入 impl 的方法体被重新编译，而它操作的是宿主对象"。R4 完成统一寻址后，用哨兵 `MetaMangleObjectListArg` 验证是否已随之转绿；若仍红，保持现有"干净报 E_UNSUPPORTED"的降级，并在该哨兵的 `## Description` 更新根因记录。

---

## 3. 动态库加载设计（并入本重构）

### 3.1 用户可见行为

| 库类型 | 引入方式 | 对 unit A（主编译） | 对 unit B（元编程） | 进最终程序 |
|---|---|---|---|---|
| `.penguin-lib` | `--lib` / `.penguins` 的 `lib = [...]` / `--enable-std` 自动加载 | 现状不变 | **自动可见** | 是（现状） |
| `.penguin-lib`（仅编译期用） | `--meta-lib <x.penguin-lib>` / `meta-libs = [...]` | 不可见 | 可见 | **否** |
| 原生 `.so` / `.dll` | `--meta-lib <路径或 soname>` / `meta-libs = [...]` | 不可见 | 可见（配合 `extern fun`） | **否** |

- 用户源文件里的 `extern fun` 声明由预处理自动收集进 unit B（`<meta_user_externs>`），裸顶层声明沿用现有的 `char*` 自动编组（字符串参数 `+16` 取载荷、字符串返回值 `_emperor_string_adopt_cstring` 拷贝），命名空间内声明按 `<ns>_<name>` 映射——全部复用现有规则，无新约定。
- 若 `extern fun` 的参数/返回类型是用户自定义类，该类所在文件需列入 `meta-sources`（给出明确的 `E_RESOLVE_TYPE` 提示）。

### 3.2 C 接口

```c
/* 0 = 新加载进进程；1 = 宿主进程已加载（如编译器自身的 DT_NEEDED）；-1 = 失败 */
int _emperor_penguin_jit_load_library(penguin_jit_ctx_t ctx, const _emperor_string* path);
```

- **Linux**：`dlopen(path, RTLD_NOLOAD | RTLD_NOW)` 探测 → 未加载则 `dlopen(path, RTLD_NOW | RTLD_GLOBAL | RTLD_NODELETE)`。`RTLD_GLOBAL` 让后加载的库解析到先加载的依赖（`.penguin-lib` 之间互不链接，符号靠运行时解析）；`RTLD_NODELETE` 保证类型元数据指针在会话缓存淘汰后不悬空。随后 `DynamicLibrarySearchGenerator::Load(path, GlobalPrefix)` 挂到主 `JITDylib`。
- **Windows**：`GetModuleHandleA` 探测 + `DynamicLibrarySearchGenerator::Load`，仅用 `<windows.h>`（遵守无 `winpthread` 约束）。
- 路径不含 `/` 且当前目录存在同名文件时补 `./` 前缀；系统 soname 原样交给 `dlopen`。
- `meta_stubs.c`、`core_builtin.penguin`、`BabyPenguin/Builtin.penguin`（镜像同步）同步新增声明。

### 3.3 unit B 接入库（MetaUnitBuilder）

**底座与库的重叠去重**（规则集中在一处）：

| 重叠 | 规则 |
|---|---|
| `src/utils.penguin`：底座有，`libemperorpenguin-std.penguin-lib` 也带 | 若本次加载了该库 → 底座跳过 `utils.penguin`，用库带的（其模板带 `is_lib_source`，已发货实例合法走"只声明不定义"） |
| `emperor.BoundType` 等 12 个 bound/ast 文件：底座有，`libemperorpenguin.penguin-lib` 也导出（编译 LSP、tools、编译器自身时会传入） | unit B 中注入器遇到底座已注册的符号 → 跳过该条目（保留底座版本）；底座未覆盖的导出（`emperor.demangle_name` 等）正常注入 |
| `core_builtin.penguin` | 底座永远放最前，库从不打包它 |
| `io.penguin` | 补入 unit B（`std_io_*` 已在宿主 `core_builtin.c` 中；未引用的 extern 由发射器丢弃） |

**Monomorphize 守卫**：命中已发货实例名但模板既非库源也非 `__builtin.*` 时目前报 `E_DUPLICATE_SYMBOL`；unit B 下若模板属于底座集合则忽略该发货条目（本地编译），其余情况保持报错。

**缓存指纹**（`SemanticMetaSeed`）：新增 `metalibs`（每个库的名称、路径、文件大小、libmeta 文档、verbatim 源码）、`nativelibs`、`userexterns` 三个 section，库重编后不会误命中旧会话。

### 3.4 驱动脚本

`emperor_penguin` / `emperor_penguin.bat`：full 模式识别 `--meta-lib`，**只**转发给发射器，不加入链接输入 `LIBS`；更新 `--help`。Linux `-enable-meta` 链接加 `-ldl`。

---

## 4. 实施顺序（每步独立提交、独立可验收）

分支：`feature/meta-engine-refactor`。**R0 → R5 的每一步都要求 `Tests/MetaProgramming/*` + `Tests/DynamicLinkTest/*` 全绿、`make bootstrap` 收敛**，重构步骤不引入行为变化。

### R0：建立安全网（不改产品代码）

- 补充缺失的回归用例，锁定当前正确行为：
  - `MetaFunSameShortNameInTwoNamespaces.md`：`std.foo` 与顶层 `foo` 并存，各自被调用（**预期当前在 Pass2/Pass3 上红**，作为 C2 的红色哨兵，`Apply To` 含 BabyPenguin？——否，BabyPenguin 无 JIT；`Apply To` 写 Pass2、Pass3 并在 Description 注明"应随 C2 修复转绿"）。
  - `MetaNestedCallReturnChannel.md`：`#fun` A 返回 string，其 JIT 执行路径中经 `penguin_meta_specialize` 触发 `#specializing` 门控 `#fun` B（返回 type）。断言 A 的返回值正确（C1 哨兵）。
  - `MetaUserSrcGlobalsGc.md`：`meta-sources` 中带字符串/引用初值的全局变量，`#fun` 内 `__builtin.gc_collect()` 后仍正确（C4/F8 哨兵）。
- 为 `MetaCallerStub` 将要抽出的纯逻辑（参数种类 → LLVM 类型、返回种类 → 取回方式）先写表格驱动的单元测试（`EmperorPenguin.Tests`，`BatchBoundTest` 风格，断言完整输出）。
- 验收：哨兵按预期红/绿；记录基线耗时（`--filter MetaProgramming/*`）。

### R1：拆分 MetaEngine（纯结构，零行为变化）

- 新建 `MetaTypes` / `MetaSession` / `MetaFunSynth` / `MetaBodyRewrite` / `MetaUnitBuilder` / `MetaCallerStub` / `MetaHostBridge`，方法体**逐字搬运**，`MetaEngine` 变为编排层。
- 迁移 7 个调用点到 `MetaEngine.call(bmf, args)`；删除 5 个死入口。
- `SemanticMetaRewrite` 拆出 `SemanticMetaSeed`。
- 同步 5 个 `.penguins` 源集。
- 验收：全量 `make test` 与重构前逐字节一致（对比 `build/testruns/latest.json`），`make bootstrap` md5 收敛，`make lsp` / `make tools` / `make tools-test` 通过。

### R2：统一值模型 + 上下文栈（修 C1、C2、C3、S5）

- 引入 `MetaValue` 与 `MetaRegistry`；5 个取值 responder 合并为 `penguin_meta_get_value`，返回值改为"登记后返回句柄"。
- 宿主桥接改为表驱动；`MetaHostContext` 入栈/出栈；重入保护改用 `full_name`。
- `MetaBodyRewrite` 改用统一 AST 访问器（修 C6）。
- 验收：R0 的三个哨兵全部转绿；现有全部元编程测试输出不变。

### R3：JIT 加载原语

- `_emperor_penguin_jit_load_library` 双端实现 + 桩 + 镜像声明 + `test_jit.cpp` 自测（新加载 / 已加载 / 找不到三种返回码）。
- 验收：`make release_win`（无 POSIX 头泄漏、无 `winpthread`）、两个 `dotnet test` 项目。

### R4：unit B 接入动态库

- `main.penguin` → `EmperorPenguinCompiler` → `SemanticModel` → `MetaSession` 透传库信息（`sources` / `meta_docs` / `instances` / `so_paths` / `lib_names`）。
- `MetaUnitBuilder` 实现底座去重规则；`dynlib.penguin` 注入器与 Monomorphize 守卫增加 unit B 分支。
- 全局变量统一寻址 + `__penguin_module_init`（§2.6）。
- `SemanticMetaSeed` 指纹扩展。
- 新增测试：`MetaCallLibFunction` / `MetaCallLibClassAndMethod` / `MetaCallLibGenerics` / `MetaCallLibRecursiveDeps` / `MetaCallLibGlobals`（含 `gc_collect` 后存活）/ `MetaAutoStdJson`（`#fun` 用 `std.JsonReader`）。
- 验收：`make bootstrap` 收敛；`make lsp` + `make tools`（`libemperorpenguin.penguin-lib` 消费方零冲突）；`DynamicLinkTest/*`、`MetaProgramming/*`、`GcTest/*` 全绿；复核 `MetaMangleObjectListArg` 是否转绿。

### R5：`--meta-lib` 与原生动态库

- `CompilerConfig` / `Project` 解析 `--meta-lib`、`meta-libs`；`main.penguin` 分流（`.penguin-lib` 走 `load_lib_chain` 仅送 unit B；其余送原生加载列表）；驱动脚本只转发不链接。
- 预处理自动收集用户 `extern fun` → `<meta_user_externs>`。
- 新增测试：`MetaOnlyPenguinLib`（产出 exe 无 `DT_NEEDED`）、`MetaCallNativeLibm`（`extern fun floor` + `--meta-lib libm.so.6`）、`MetaCallNativeLibNotFound`（负向，清晰报错）、`MetaCallCustomCSo`（字符串参数/返回值往返）。
- 验收：`make release` + `make release_win` + `make lsp` + `make tools` + `make tools-test` + 全量 `make test`；中英双语文档同步。

### R6（可选，性能，逐项独立开关）

仅在 R1–R5 全绿后评估，每项独立提交、独立回滚：

1. **同批 `#fun` 一次性登记地址**（P1）：`register_symbols()` 把本次模块里所有 `#fun` 的指针都记入 `compiled`。预计 3 个 `#fun` 从 8.6 s 降到 ~5.4 s。
2. **宿主已有符号降为声明**（P2）：喂给 JIT 前，凡是宿主 `dlsym` 可见的函数改为 `declare`。预计首次 JIT 1.8 s → ~0.2 s。
3. **Hello World 不触发 unit B**（P3）：对库已发货的泛型实例跳过 `#specializing` 回调（消费方本就只声明不定义其方法体）。需逐个确认 `json.penguin` 的门控在"只声明"实例上是否有可观察副作用，确认无才做。
4. **底座 AST 缓存**（P4）：复用 `SourceInput.preparsed_defs`。

> **不实施**：把底座换成直接消费 `libemperorpenguin.penguin-lib`（旧方案的 M5）。它要求"底座符号来自动态库、`#fun` 自己的代码在 JIT 模块里"跨两个模块共享类型元数据与 GC 根协议——正是 §0 非目标里那类高风险项。R6-2 能拿到它的大部分收益而不引入跨模块风险。

---

## 5. 风险与应对

| 风险 | 应对 |
|---|---|
| 重构过程中行为漂移 | R1 严格"逐字搬运 + 全量输出逐字节对比"；每步独立提交，可单独回退 |
| BabyPenguin（pass1 引导编译器）对新代码形状的编译缺陷（如 `MetaHost.penguin:56-63` 记录的全局寄存器问题） | pass1 只需能**编译**新代码；保持"函数入口一次性别名全局到局部"的写法；`make bootstrap` 是每步门禁 |
| 新增文件漏登记到某个 `.penguins` | 文件头注释列出 5 个源集；`make lsp` / `make tools` / `make release_win` 纳入门禁 |
| 宿主已加载库被重复初始化冲掉编译器状态 | 加载接口区分 0/1；返回 1 的库永久跳过 `__penguin_lib_init` |
| LSP 长驻进程中 `.penguin-lib` 重编后 `dlopen` 仍返回旧映像 | 文档记录此 POSIX 限制；如需热重载，后续按内容哈希复制到临时路径再加载 |
| Windows 构建破坏 | `penguin_jit.cpp` 仅用 `<windows.h>`；`Builtin.penguin` 与 `core_builtin.penguin` 镜像同步；`meta_stubs.c` / `DynlibStub.penguin` 同步；R3/R5 跑 `make release_win` |
| `--meta-lib` 被驱动脚本误链接进最终程序 | 脚本单独解析该选项，只进 `EMITTER_ARGS`；`MetaOnlyPenguinLib` 回归锁死 |
| 哨兵测试假设错误（R0 写的"预期红"实际是绿，或反之） | R0 第一步先跑一遍确认实际状态，按实测修正 Description 与 `Apply To` |

---

## 6. 验收总表

| 阶段 | 必须通过 |
|---|---|
| 每一步 | `make bootstrap`（md5 收敛）；`Tests/MetaProgramming/*` + `Tests/DynamicLinkTest/*` 全绿或仅剩已登记哨兵 |
| R1 | 全量 `make test` 与重构前逐字节一致；`make lsp`、`make tools`、`make tools-test` |
| R2 | R0 三个哨兵转绿 |
| R3 / R5 | `make release_win`；`BabyPenguin.Tests` + `EmperorPenguin.Tests` |
| R4 | `make lsp` + `make tools`；`GcTest/*`；复核 `MetaMangleObjectListArg` |
| R5 | `make release`；全量 `make test`；中英文文档 |
