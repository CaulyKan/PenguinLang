# 元编程调用动态库实施方案（Meta + Dynlib / Native Shared Library）

日期：2026-12-02
状态：已由 `.agents/plans/meta-engine-refactor.md` 取代（动态库加载设计完整并入该方案 R3–R5）

---

## 0. 目标与范围

让 EmperorPenguin 的编译期元编程（`#fun`、模板值参数、编译期代码生成等，通过 LLVM ORC JIT 在编译期间执行）能够直接调用动态库中的已编译代码，同时覆盖两类动态库：

1. **PenguinLang 动态库（`.penguin-lib`）**
   - 编译时通过 `--lib`（含 `.penguins` 中的 `lib = [...]` 以及默认开启的 `--enable-std` 自动加载的 `libemperorpenguin-std.penguin-lib`）引入的库及其递归依赖链，**默认自动对元编程可见**。
   - `#fun` 中可直接调用 `.penguin-lib` 导出的普通函数、类/方法、枚举、接口虚方法、已发货泛型实例、新单态化泛型（如 `std.Vector` / `std.HashMap` / `std.JsonReader`）以及读取/修改其全局变量。
   - 同时支持**编译期专用 `.penguin-lib`**（通过 `--meta-lib <foo.penguin-lib>` 或 `.penguins` 中的 `meta-libs = [...]` 引入）：仅对元编程可见，不写入最终程序的 `.libs`，不链接进产出可执行文件。
2. **原生 C / 系统动态库（`.so` / `.dll`）**
   - 通过 `--meta-lib <path-or-soname>` 或 `meta-libs = [...]`（如 `--meta-lib libm.so.6`、`--meta-lib ./libmyffi.so`）加载原生共享库进 JIT。
   - 配合 `extern fun`（裸顶层自动 `char*` 编组，命名空间内按 `<ns>_<name>` 映射），在 `#fun` 中直接调用外部 C/Rust/系统函数；用户源文件里的 `extern fun` 声明自动收集给元编程编译单元，无需强迫用户另配 `--meta-src`。

### 范围边界（默认决策）

- **保持现有元编程底座（`base_meta_sources()` ~4300 行）不变**，通过精准去重解决与 `libemperorpenguin-std.penguin-lib` / `libemperorpenguin.penguin-lib` 的重叠冲突；把“彻底用编译器动态库替换 `base_meta_sources()`”列为 **M5（可选独立演进）**，不阻塞主目标。
- **不新增代码内 `#load_lib("...")` 指令**（保持依赖声明集中在 CLI 与 `.penguins` 项目配置中，构建确定性、缓存指纹与安全边界更清晰；若后续需要，可在 M1–M4 底座上以薄语法糖追加）。
- **平台范围**：
  - `.penguin-lib` 动态库机制当前在 Linux ELF 上完整受支持（Windows 发行版仍是单体 exe）；
  - 原生动态库加载原语（M1）在 Linux 与带 `-enable-meta` 的 Windows 构建上双端实现，严守无 `winpthread` / 无裸 POSIX 头约束。

---

## 1. 现状分析与核心缺口

经对源码的全面勘察，当前元编程调用动态库存在 **5 个关键缺口**：

| # | 缺口 | 涉及代码位置 | 当前表现 |
|---|---|---|---|
| 1 | **JIT 引擎无动态库加载接口** | `EmperorPenguin/std/c/penguin_jit.h`, `penguin_jit.cpp:56-85`, `meta_stubs.c` | `_emperor_penguin_jit_create` 仅挂了 `DynamicLibrarySearchGenerator::GetForCurrentProcess(GlobalPrefix)`，只能解析宿主编译器进程内已有符号，无法加载用户 `.penguin-lib` 或第三方 `.so`/`.dll`。 |
| 2 | **unit B 完全隔离于 `--lib` / `libmeta`** | `EmperorPenguin/main.penguin:279-302, 439-450`, `src/meta/MetaEngine.penguin:534-580`, `src/bound/SemanticMetaRewrite.penguin:1256-1290` | `lib_state`（`sources` / `meta_docs` / `instances` / `so_paths`）仅传给 unit A，从未传给 `MetaEngine` 和 unit B 的嵌套 `EmperorPenguinCompiler`。连自动加载的 `libemperorpenguin-std.penguin-lib` 和 `io.penguin` 在 `#fun` 内都不可见。 |
| 3 | **`base_meta_sources()` 与标准/编译器库重叠** | `src/meta/MetaEngine.penguin:1900-1921`, `EmperorPenguinStd.penguins`, `EmperorPenguinLib.penguins` | `base_meta_sources()` 固定编译了 `utils.penguin` 与 12 个 `emperor.*` 绑定/AST 源文件；而 `libemperorpenguin-std.penguin-lib` 也打包了 `utils.penguin`，`libemperorpenguin.penguin-lib` 也导出了 `emperor.*`。直接叠加会触发重定义错误或 Monomorphize 模板归属守卫报错。 |
| 4 | **unit B 全局变量地址分裂 + 无初始化 / 无 GC 根** | `src/llvm/LLVMGlobals.penguin:134-187`, `src/llvm/LLVMEmitter.penguin:849-950`, `std/c/penguin_jit.cpp:118-127` | (a) `.penguin-lib` 依赖消费方重定义全局变量 + `-rdynamic` GOT 介入，但在 JIT 场景下 `.so` 先被 `dlopen`，unit B 若再定义同名 global（即使改成 `WeakAnyLinkage`），ORC `JITDylib` 优先命中自己的副本，导致 `.so` 与 JIT 代码读写**两份不同内存**！(b) unit B 从不执行 `@main`，导致动态库/本地全局变量的 `<init>` 函数、字符串字面量写入和 `_emperor_gc_add_root` / `_emperor_gc_scan_add`（历史缺口 F8）从未运行。 |
| 5 | **全种子缓存指纹 & 驱动脚本未感知动态库** | `src/bound/SemanticMetaRewrite.penguin:1109-1212`, `src/project/CompilerConfig.penguin`, `Project.penguin`, `emperor_penguin`, `emperor_penguin.bat` | `compute_meta_seed_fingerprint()` 未折叠动态库信息，库重编后可能误命中旧 JIT 缓存；CLI/项目文件/驱动脚本尚无 `--meta-lib` / `meta-libs` 入口，也未收集用户源文件的 `extern fun` 声明。 |

> 注：现有 `Tests/DynamicLinkTest/MetaFunDirectCall.md` 与 `MetaFunFromLib.md` 能跑通，仅仅是因为包含 `#fun` 的库文件以源码原文（`kind:"source"`）随 `libmeta` 分发并在 unit A 中被收集进 `all_meta_function_defs`——`.so` 本身从未被加载或调用。

---

## 2. 总体架构与关键技术设计

### 2.1 数据流全景

```
CLI (--lib / --meta-lib / --enable-std) & .penguins (lib / meta-libs)
  │
  ├─► main.penguin
  │     ├─ lib_state       = load_lib_chain(config.lib_paths, exe_dir)        // 进 unit A + unit B + .libs
  │     ├─ meta_pl_state   = load_lib_chain(meta_penguin_libs, exe_dir)       // 仅进 unit B (不进 unit A / .libs)
  │     └─ meta_native_libs: List<string>                                     // 仅进 JIT dlopen/LoadLibrary
  │
  ├─► EmperorPenguinCompiler / SemanticModel (unit A)
  │     ├─ 透传合并后的 meta_lib_sources / meta_lib_docs / meta_lib_instances
  │     │  / meta_lib_so_paths / meta_lib_names / meta_native_libs
  │     ├─ Prepass: 收集用户源文件中的 extern fun 声明 -> meta_user_externs
  │     ├─ compute_meta_seed_fingerprint(): 折叠全部库路径/大小/libmeta/externs
  │     └─ seed_meta_engine() -> MetaEngine
  │
  └─► MetaEngine.compile_meta_function() (unit B)
        1. init() -> penguin_jit_create()
        2. 按 deps-first 顺序对 meta_lib_so_paths + meta_native_libs 调用
           penguin_jit_load_library(ctx, path)
             - 返回 1 (already loaded in host) -> 记入 already_initialized_libs
             - 返回 0 (freshly loaded)         -> 待首次 unit-B 编译后跑其 lib init
             - 返回 <0                         -> 清晰报错退出
        3. 组装 unit B 输入（带去重）：
             - base_meta_sources（若 lib 中含 utils.penguin 则让位给 lib 副本）
             - io.penguin（自动补入，让 #fun 与依赖 std.io 的库都能用 std.io）
             - [可选] scheduler.penguin + --meta-src
             - 合并后的 lib sources + decl slots（按 direct/text 一致方式）
             - <meta_externs> + <meta_user_externs> + <meta_classes> + <unit_b>
        4. 编译 unit B (EmperorPenguinCompiler -> IRGenerator -> LLVMEmitter[is_unit_b=true])
             - .penguin-lib 全局变量发射为 `external global`（与 .so 共享唯一地址！）
             - 发射按库分组的幂等初始化函数 `@__penguin_lib_init_<lib>()`
               及本地全局初始化函数 `@__penguin_local_init_<tag>()`（含 GC 根登记）
        5. penguin_jit_add_module(ctx, mod, ir)
        6. 对尚未初始化的 freshly-loaded 库调用 `@__penguin_lib_init_<lib>()`，
           对本地新增全局调用 `@__penguin_local_init_<tag>()`
        7. lookup 并执行 #fun
```

### 2.2 关键难题精确设计

#### 难题 A：C++ ORC JIT 动态库加载语义（`penguin_jit.cpp`）

新增 C API：
```c
/* Return:
 *   0  = freshly loaded into the process & attached to JITDylib
 *   1  = already loaded in host process (e.g., compiler's DT_NEEDED) & attached
 *  -1  = error (details via _emperor_penguin_jit_get_error())
 */
int _emperor_penguin_jit_load_library(penguin_jit_ctx_t ctx, const _emperor_string* path);
```

实现要点：
1. **路径规范化**：在 Linux 上，若 `path` 不包含 `/` 但当前目录下存在同名文件（例如命令行传入 `--lib foo.penguin-lib`），加载前补前缀 `./`，防止 `dlopen` 误查系统库路径而报找不到文件；若文件不存在（如 `libm.so.6`），原样交给 `dlopen` 走系统动态链接器搜索路径。
2. **Linux（`#ifndef _WIN32`）**：
   - 先用 `void* existing = dlopen(resolved.c_str(), RTLD_NOLOAD | RTLD_NOW);` 探测是否已在宿主进程加载。
   - 若 `existing == nullptr`，执行 `void* h = dlopen(resolved.c_str(), RTLD_NOW | RTLD_GLOBAL | RTLD_NODELETE);`：
     - **`RTLD_GLOBAL`**：必须！`.penguin-lib` 链接时不链接依赖库也不链接 `libcore_builtin.a`；按 `deps-first` 顺序逐个 `RTLD_GLOBAL` 加载后，下游库（如 `mid.penguin-lib`）的未定义符号自动解析到上游库（`std.penguin-lib`）和宿主编译器（`-rdynamic`）的 `_emperor_*` 符号。
     - **`RTLD_NODELETE`**：必须！保证库的元数据指针（`EmperorClassMetadata*`）与函数指针在 JIT 会话关闭或缓存淘汰后绝不悬空，GC 扫描永远安全。
   - 使用 `DynamicLibrarySearchGenerator::Load(resolved.c_str(), GlobalPrefix)` 将其显式挂载到 `ctx->jit->getMainJITDylib()`（若该库对当前 `ctx` 已挂载过则直接跳过，在 `penguin_jit_ctx_s` 中用 `std::unordered_set<std::string> loaded_libs` 去重）。
   - 返回 `existing != nullptr ? 1 : 0`。
3. **Windows（`#ifdef _WIN32`）**：
   - 仅使用 `<windows.h>`（严守无 `winpthread` / 无 POSIX 约束）。
   - 先用 `GetModuleHandleA` 探测是否已加载，再通过 `DynamicLibrarySearchGenerator::Load(resolved.c_str(), GlobalPrefix)` 加载 DLL 并挂进 `MainJITDylib`。
4. **跨模块类型元数据一致性验证**：
   - 已核实 `EmperorPenguin/std/c/penguinlang_interop.c` 中 `_emperor_vtable_lookup`、`_emperor_isinstance`、`_emperor_check_class` 全部按 `strcmp` 比对类型名/接口 ID 字符串，不依赖元数据地址同一性，因此 unit B 与 `.so` 各自的 `private constant @<name>_metadata` 完全兼容。

#### 难题 B：`base_meta_sources()` 与标准库 / 编译器库的重叠去重

分析当前 `base_meta_source_rel_paths()`（`MetaEngine.penguin:1900-1921`）：
- `core_builtin.penguin`：永远放最前（`.penguin-lib` 从不打包 `core_builtin.penguin`）。
- `src/utils.penguin`：**与 `libemperorpenguin-std.penguin-lib` 重叠**！
  - **策略**：检查即将注入 unit B 的 `meta_lib_sources` 中是否已经包含以 `utils.penguin` 结尾（或同名）的源文件。
    - 若包含（例如自动加载或显式加载了 `libemperorpenguin-std.penguin-lib`）：**`base_meta_sources()` 跳过 `src/utils.penguin`**，让位给 lib 提供的 `utils.penguin`！这样 `utils.penguin` 仍位于 `is_lib = true` 区间，它的模板具有 `is_lib_source = true`，命中 `lib_instances` 中的 `_utils.List__*` 时合法地走 declare-not-define 链接到进程已加载的 `libemperorpenguin-std.penguin-lib`，既零冲突又省去重编基础容器实例化。
    - 若不包含：照常从 `base_meta_sources()` 读取 `EmperorPenguin/src/utils.penguin`。
- `io.penguin`：补入 `base_meta_sources()`（或仅在 `meta_lib_sources` 非空时 / 始终加载）。因为 `std_io_*` 符号已在编译器宿主进程里（来自 `core_builtin.c`），补入 `io.penguin` 后既能让 `#fun` 使用 `std.io.*`，也能避免依赖 `std.io.File` 的 `.penguin-lib` 在 unit B 中报 `E_RESOLVE_TYPE`。（需确认未引用的 `extern` 由 `LLVMEmitter` 丢弃，且不与现有测试冲突。）
- `libemperorpenguin.penguin-lib`（编译 `LspServer`、`penguin-tools`、编译器 exe 自身时会被 `--lib` 传入）：
  - 它导出的 `emperor.BoundType` / `emperor.AST` / `emperor.ErrorCode` 等与 `base_meta_sources()` 中 12 个 `src/bound/*`、`src/ast/*`、`src/project/ErrorCode.penguin` 重叠。
  - **策略**：
    - 在 `LibMetaInjector` 阶段 1（`dynlib.penguin`）支持 `is_unit_b` 感知：当 `model.is_unit_b == true` 且目标符号/类型已在 `scope`（由 `base_meta_sources()` 注册）中存在时，**跳过该条目的重复注册**（保留 `base_meta_sources()` 版本），而 `base_meta_sources()` 未覆盖的导出符号（如 `emperor.demangle_name`、`emperor.format_penguin_text`）正常注入为 `is_lib_export` 声明！
    - 同理，若 unit B 走 `--libmeta=text` 或 `check_lib_redefinition` 时，对 `is_unit_b` 下的 `libemperorpenguin` 重叠符号免报重定义。
    - 同时注意：针对 `libemperorpenguin` 的 `instances[]`，对属于 `base_meta_sources()` 的模板（非 `is_lib_source`）不触发 `E_DUPLICATE_SYMBOL` 守卫，而是回退本地编译或跳过 shipped 匹配（在 `is_shipped_instance` 检查中仅当 `template.is_lib_source || is_builtin` 才走 lib-export，在 `is_unit_b` 下若命中 `base_meta_sources` 重叠模板则直接忽略 shipped 列表）。

#### 难题 C：`.penguin-lib` 全局变量统一寻址与幂等初始化

这是确保 `LibGlobalInterposition` 同类库在元编程中不出段错误的核心机制：

1. **标注来源库**：
   - 在 `BoundGlobalVariableDefinition`（`src/bound/BoundDefinition.penguin`）和 `IRGlobalVariable`（`src/ir/IRModule.penguin` 或对应数据文件）上增加两个字段：
     - `is_lib_global: bool = false`
     - `source_lib_name: string = ""`
   - 在 `BuildScopesPass`（`is_lib` 区间内的 global）和 `LibMetaInjector`（`libmeta` 注入的 `"global"` 条目，带所属 `doc` 的 `meta.name`）中填充这两个字段。
2. **unit B 中库全局变量发射为 `external global`**：
   - 给 `LLVMEmitter` 增加 `is_unit_b: bool = false`（由 `MetaEngine.compile_meta_function` 设为 `true`）。
   - 在 `LLVMGlobals.emit_global_variables` 中：
     ```
     if (em.is_unit_b && gv.is_lib_global) {
         emit: @<name> = external global <llvm_type>
     } else {
         // 原有定义发射逻辑
     }
     ```
   - 效果：ORC JIT 解析 `@<name>` 时直接命中已 `dlopen` 的 `.so`（或宿主 exe）内的唯一全局地址；`.so` 内部代码与 JIT `#fun` 读写同一块内存！
3. **按库分组发射初始化函数 + GC 根登记**：
   - 在 `LLVMEmitter` 当 `em.is_unit_b == true` 时（不发射 `@main`），改为按 `source_lib_name` 分组发射：
     - 对每个有需要初始化/GC 根登记的库 `<lib>`，发射：`define i64 @__penguin_lib_init_<sanitized_lib>()`（返回 `i64 0`，直接复用已有 `_emperor_penguin_jit_call_i64_0` 跳板，无需新增 C 跳板！）：
       1. 对该库所有引用/字符串/值类/枚举型全局变量调用 `_emperor_gc_add_root` / `_emperor_gc_scan_add`；
       2. 对该库有字符串字面量初始化器的全局变量执行 `store ptr @.str..., ptr @<gv>`；
       3. 按模块顺序调用属于该库的 `init_functions`。
     - 对本地非库全局变量（如 `--meta-src` 中定义的 globals），同样发射：`define i64 @__penguin_local_init_<module_tag>()`，覆盖 GC 根登记（顺带补齐历史缺口 F8）+ 字符串初始化 + `<init>` 调用。
   - **重要**：在 `penguin_jit.cpp` 中，`@__penguin_lib_init_*` 和 `@__penguin_local_init_*` 可以照常 `WeakAnyLinkage`（不同 `<lib>` 和 `<module_tag>` 名字互不冲突）。
4. **宿主侧“仅初始化一次”协调（`MetaEngine`）**：
   - `MetaEngine` 维护 `initialized_libs: mut _utils.List<string>` 与 `local_globals_initialized: mut bool = false`。
   - 调用 `penguin_jit_load_library(ctx, so_path)` 时：
     - 若返回 `1`（宿主进程已加载过，如 `libemperorpenguin-std` / `libemperorpenguin`），立即将该 `lib_name` 加入 `initialized_libs`（**绝不重新初始化宿主已活的全局变量**！）。
     - 若返回 `0`（新加载的用户 `.penguin-lib`），暂不加入。
   - 在 `compile_meta_function` 的 `penguin_jit_add_module` 之后：
     - 遍历 `meta_lib_names`，对尚未在 `initialized_libs` 中的每个 `<lib>`：lookup `@__penguin_lib_init_<sanitized_lib>`，若非空则调用 `penguin_jit_call_i64_0(init_ptr)`，然后标记为已初始化；
     - 若 `!this.local_globals_initialized`：lookup `@__penguin_local_init_<module_tag>`，若非空则调用并置 `true`。
   - 注意：同一个动态库在单次编译期间跨多个 `#fun` 调用时，其全局变量只初始化一次并保持状态（与普通进程加载动态库的语义一致）。

#### 难题 D：用户源文件 `extern fun` 自动收集（服务原生 C 动态库）

- 在 `SemanticMetaRewrite.run_prepass`（`src/bound/SemanticMetaRewrite.penguin`）收集 `#fun`/`#class` 的同时，遍历用户源文件的顶层及命名空间定义，收集所有 `is_extern == true` 的 `FunctionDefinition`（排除来自 `core_builtin.penguin`、`io.penguin`、`scheduler.penguin` 及 `is_lib` 源码的声明，避免重复）。
- 按其所属命名空间还原为声明文本（顶层保持裸 `extern fun ...;`，命名空间内包裹 `namespace X { extern fun ...; }`），拼成 `meta_user_externs: string` 传入 `MetaEngine` 作为 `<meta_user_externs>` 源输入喂给 unit B。
- 裸顶层 `extern fun` 在 unit B 中自动沿用 `LLVMEmitter` 现有的 `bare_libc_externs` 规则（`string` 参数自动 `+16` 取 `char*`，`string` 返回值自动 `_emperor_string_adopt_cstring` 拷贝成 GC 字符串！）。
- 若 `extern fun` 的参数/返回类型引用了用户自定义类，则仍需将该类所在文件加入 `--meta-src`（否则类型解析会报清晰错误提示）。

#### 难题 E：独立 `--meta-lib` / `meta-libs` 与驱动脚本分流

1. **CLI 与项目配置**：
   - `CompilerConfig.penguin`：新增 `meta_lib_paths: _utils.List<string>`，解析 `--meta-lib <path>` / `--meta-lib=<path>`（可重复）。
   - `Project.penguin`：新增 `meta_libs: _utils.List<string>`，解析 `meta-libs = [...]`（或 `meta_libs = [...]`）。
   - `main.penguin`：
     - 预扫描 `.penguins` 时，若 `meta_libs` 条目以 `.` 开头、含 `/` 或在项目目录下作为文件存在，则按项目目录拼相对路径；若为系统库名（如 `libm.so.6`），保持原样。
     - 对 `config.meta_lib_paths` 逐项分流：
       - 若文件存在且 `read_lib_footer(p).found`（或后缀为 `.penguin-lib`）→ 归入 `meta_penguin_lib_paths`，当 `dl_enabled && dynlib_available()` 时调用 `load_lib_chain` 加载得到 `meta_lib_state`（**仅传给 unit B，绝不合并进 unit A 的 `inputs`，也不写入 `.libs`**！）；
       - 否则 → 归入 `meta_native_lib_paths`（直接交给 `MetaEngine` 传给 `penguin_jit_load_library`）。
     - 合并进 unit B 的库视图 = `lib_state`（unit A 的 `--lib` 链） ∪ `meta_lib_state`（按 `lib_name` 去重，保持 deps-first 顺序）。
2. **外部驱动脚本**：
   - `EmperorPenguin/emperor_penguin`（bash）与 `EmperorPenguin/emperor_penguin.bat`（Windows）：
     - 在 full 模式选项解析中显式识别 `--meta-lib <val>` / `--meta-lib=<val>`：若本地文件存在则转绝对路径后**仅**加入 `EMITTER_ARGS`（**绝不加入 `LIBS`**），不存在（系统 soname）则原样加入 `EMITTER_ARGS`。
     - 更新 `--help` 输出。
     - Linux 链接 `-enable-meta` 时确认链接 `-ldl`（兼容老版本 glibc）。
3. **缓存指纹与增量会话**：
   - `SemanticMetaRewrite.compute_meta_seed_fingerprint()` 新增 3 个 section：
     - `metalibs`：折叠 unit B 消费的所有 `.penguin-lib` 的 `lib_name`、`so_path`、文件字节数（`_utils.file_size`）、`doc_json`、verbatim 源码文本与 `instances`；
     - `nativelibs`：折叠所有 `meta_native_libs` 的路径（本地存在时附文件字节数）；
     - `userexterns`：折叠 `meta_user_externs` 文本。
   - `IncrementalSession`（`main.penguin:366-391`）：当 `meta_lib_paths` 非空时先与 `--meta-src` 一致回退全量编译（并打印 note），并在普通 `--incremental` 路径下也把 `lib_state` 的元编程所需字段透传给 `IncrementalSession`，确保带 `--lib` 的增量编译与全量编译行为一致。

---

## 3. 分阶段实施计划（Milestones）

每个里程碑独立可提交、独立可验收；开始前创建功能分支 `feature/meta-call-dynlib`。

### Milestone 1：JIT 动态库加载原语与双端封装

**改动文件：**
- `EmperorPenguin/std/c/penguin_jit.h`：声明 `_emperor_penguin_jit_load_library`
- `EmperorPenguin/std/c/penguin_jit.cpp`：实现 `_emperor_penguin_jit_load_library`（Linux `dlopen` 探测 + `RTLD_NOW | RTLD_GLOBAL | RTLD_NODELETE` + `DynamicLibrarySearchGenerator::Load`；Windows `GetModuleHandleA` + `DynamicLibrarySearchGenerator::Load`；`loaded_libs` 去重）
- `EmperorPenguin/std/c/meta_stubs.c`：添加强桩 `_emperor_penguin_jit_load_library` 返回 `-1`
- `EmperorPenguin/std/c/test_jit.cpp`：补充 C++ 侧加载动态库（如加载一个小 `.so` 或 `libm`）并 lookup/call 的自测
- `EmperorPenguin/std/penguin/core_builtin.penguin` & `BabyPenguin/Builtin.penguin`：双侧镜像同步添加 `extern fun penguin_jit_load_library(ctx: u64, path: string) -> i32;`
- `EmperorPenguin/emperor_penguin`：确认 Linux `-enable-meta` 链接带 `-ldl`

**验收门禁：**
- 编译并运行 `test_jit` 验证加载外部 `.so` 与重复加载返回码（`0` vs `1`）及错误路径返回 `-1`；
- `dotnet build` + 两个 `dotnet test` 项目（`BabyPenguin.Tests`、`EmperorPenguin.Tests`，分项目 `-m:1`）；
- `make release_win` 验证 Windows 交叉编译无 POSIX 头文件泄漏与无 `winpthread` 依赖。

---

### Milestone 2：Unit B 接入 `--lib`（`.penguin-lib`）符号、泛型与 `.so` 加载

**改动文件：**
- `EmperorPenguin/main.penguin`：将 `lib_state` 的 `sources` / `meta_docs` / `instances` / `so_paths` / `lib_names` 透传给 `EmperorPenguinCompiler`（及 `IncrementalSession`）
- `EmperorPenguin/src/bound/EmperorPenguinCompiler.penguin`：新增 `meta_lib_*` 字段并透传给 `SemanticModel`
- `EmperorPenguin/src/bound/SemanticModel.penguin`：新增 `meta_lib_*` 字段
- `EmperorPenguin/src/bound/SemanticMetaRewrite.penguin`：
  - `seed_fresh_meta_engine()` / `adopt_cached_meta_engine()` 透传 `meta_lib_*` 至 `MetaEngine`
  - `compute_meta_seed_fingerprint()` 新增 `metalibs` section
- `EmperorPenguin/src/meta/MetaEngine.penguin`：
  - 新增 `lib_sources` / `lib_meta_docs` / `lib_instances` / `lib_so_paths` / `lib_names` 及 `loaded_so_paths` / `already_loaded_libs` 状态
  - `init()` 后按 `deps-first` 顺序加载 `lib_so_paths`
  - `compile_meta_function()`：
    - `base_meta_sources()` 去重（`utils.penguin` 让位规则 + 补入 `io.penguin`）
    - 按与 unit A 相同的 `is_lib` / `is_lib_decl_slot` 规则拼入 `lib_sources`，设置嵌套 `compiler.lib_instances` 与 `compiler.prebuilt_lib_metas`
- `EmperorPenguin/std/penguin/dynlib.penguin` & `EmperorPenguin/src/bound/SemanticMonomorphizeSpecialize.penguin`：
  - `LibMetaInjector` 在 `model.is_unit_b` 下跳过已被 `base_meta_sources()` 定义的重叠符号（保障 `libemperorpenguin.penguin-lib` 消费方如 LSP / tools 零冲突）
  - Monomorphize shipped-instance 守卫在 `is_unit_b` 下兼容 `base_meta_sources()` 重叠模板

**新增 Markdown 测试（`Tests/DynamicLinkTest/`，Pass3）：**
- `MetaCallLibFunction.md`：`#fun` 调用 `--lib` 导出的普通函数（含基础类型、字符串返回值与参数）
- `MetaCallLibClassAndMethod.md`：`#fun` 实例化 `--lib` 导出的引用类/值类/枚举并调用其方法与接口虚方法
- `MetaCallLibGenerics.md`：`#fun` 使用 `--lib` 已发货泛型实例（如 `std.Vector<i64>`）以及在 unit B 中新单态化的泛型实例（如 `std.Vector<string>`）
- `MetaCallLibRecursiveDeps.md`：3 阶段测试（`std` <- `mid` <- exe），`#fun` 调用 `mid` 的导出函数，验证 `deps-first` + `RTLD_GLOBAL` 传递解析
- `MetaCallAutoStdJson.md`（或用 `libemperorpenguin-std.penguin-lib`）：`#fun` 直接使用 `std.JsonReader` / `std.HashMap` 在编译期解析 JSON 并拼接常量结果

**验收门禁：**
- `make bootstrap`（验证 pass4 == pass5 exe + lib md5 收敛）
- `make lsp` + `make tools` + `make tools-test`（验证消费 `libemperorpenguin.penguin-lib` 且含 `#fun` 的 `argparse` 路径完全兼容）
- `make test TEST_ARGS="--filter DynamicLinkTest/*"` & `make test TEST_ARGS="--filter MetaProgramming/*"` 全绿

---

### Milestone 3：Unit B 全局变量统一寻址、按库幂等初始化与 GC 根登记

**改动文件：**
- `EmperorPenguin/src/bound/BoundDefinition.penguin`：`BoundGlobalVariableDefinition` 新增 `is_lib_global: bool`、`source_lib_name: string`
- `EmperorPenguin/src/bound/SemanticBuildScopes.penguin` & `EmperorPenguin/std/penguin/dynlib.penguin`：填充 `is_lib_global` 与 `source_lib_name`
- `EmperorPenguin/src/ir/IRModule.penguin`（及 `IRGenerator.penguin`）：`IRGlobalVariable` 与对应 `init_functions` 记录 `is_lib_global` / `source_lib_name`
- `EmperorPenguin/src/llvm/LLVMEmitter.penguin` & `EmperorPenguin/src/llvm/LLVMGlobals.penguin`：
  - 新增 `emitter.is_unit_b: bool`
  - `is_unit_b && gv.is_lib_global` 时发射 `external global`
  - `is_unit_b` 时发射 `@__penguin_lib_init_<sanitized_lib>()` 与 `@__penguin_local_init_<tag>()`（含 `_emperor_gc_add_root` / `_emperor_gc_scan_add`、字符串字面量写入、`<init>` 调用，返回 `i64 0`）
- `EmperorPenguin/src/meta/MetaEngine.penguin`：
  - 设置 `emitter.is_unit_b = true`
  - 跟踪 `initialized_libs`（预填 `load_library` 返回 `1` 的宿主已加载库）与 `local_globals_initialized`
  - 模块加载后按需调用一次对应 init 函数

**新增 Markdown 测试：**
- `Tests/DynamicLinkTest/MetaCallLibGlobals.md`：`#fun` 调用带静态初始值（`counter = 7`）、字符串初始值及函数调用初始化器（`label = make_default()`）的 `.penguin-lib` 全局变量，验证多个 `#fun` 调用间状态共享与一致性，且触发 `gc_collect()` 后全局引用不崩溃（验证 GC 根生效）
- `Tests/MetaProgramming/MetaUserSrcGlobalsGc.md`：`--meta-src` 中带字符串/对象初始化器的全局变量在 `#fun` 中正常初始化且经 `gc_collect()` 存活（同时闭合历史缺口 F8）

**验收门禁：**
- `make bootstrap`（收敛）
- 全量 `DynamicLinkTest/*` + `MetaProgramming/*` + `GcTest/*` 全绿
- 两个 `dotnet test` 项目全绿

---

### Milestone 4：原生 C 动态库与独立 `--meta-lib` / `meta-libs` 入口

**改动文件：**
- `EmperorPenguin/src/project/CompilerConfig.penguin`：解析 `--meta-lib <path>` / `--meta-lib=<path>`
- `EmperorPenguin/src/project/Project.penguin`：解析 `meta-libs = [...]` / `meta_libs = [...]`
- `EmperorPenguin/main.penguin`：
  - 预扫描 `.penguins` 的 `meta_libs`
  - 分流 `.penguin-lib`（单独 `load_lib_chain` 仅送 unit B，不入 unit A / `.libs`）与原生 `.so`/`.dll`（送 `meta_native_libs`）
  - 更新 `--help`
- `EmperorPenguin/emperor_penguin` & `EmperorPenguin/emperor_penguin.bat`：
  - full 模式识别 `--meta-lib` 并仅转发给 emitter（不入 `LIBS`）
  - 更新 `--help`
- `EmperorPenguin/src/bound/SemanticMetaRewrite.penguin`：
  - prepass 自动收集用户源文件的 `extern fun` 声明生成 `meta_user_externs`
  - `compute_meta_seed_fingerprint()` 折叠 `nativelibs` 与 `userexterns`
- `EmperorPenguin/src/meta/MetaEngine.penguin`：
  - 加载 `meta_native_libs`
  - 将 `<meta_user_externs>` 喂入 unit B
- `EmperorPenguin/src/project/DynlibStub.penguin`：同步任何新增接口/字段，保持 Pass1/Pass2 编译兼容
- `Tests/Program.cs`（若测试 runner 需要）：检查是否需要让多阶段测试支持编译一个小 C `.so` 夹具（或用系统 `libm.so.6` + `Build` 阶段测试 `--meta-lib <foo.penguin-lib>`）

**新增 Markdown 测试：**
- `Tests/DynamicLinkTest/MetaOnlyPenguinLib.md`：Build 1 编译 `codegen.penguin-lib`，Build 2 用 `--meta-lib ${WORKDIR}/codegen.penguin-lib`（**不**传 `--lib`）编译 exe，`#fun` 调用 `codegen` 生成常量；验证产出 exe 正常运行且 `readelf -d` / 删除 `.penguin-lib` 后 exe 仍可独立运行（不带 `DT_NEEDED` 依赖）
- `Tests/MetaProgramming/MetaCallNativeLibm.md`：在同文件声明 `extern fun floor(x: double) -> double;` + `#fun`，通过 `--meta-lib libm.so.6` 在编译期调用原生系统库函数
- `Tests/MetaProgramming/MetaCallNativeLibNotFound.md`（负向测试）：`--meta-lib /nonexistent/libnope.so` 给出清晰错误信息并以非零退出码终止
- `Tests/MetaProgramming/MetaCallCustomCSo.md`（或夹具脚本测试）：验证带 `string` 参数与返回值的裸顶层 `extern fun` 通过 `--meta-lib` 自动完成 `char*` 编组往返

**验收门禁：**
- `make bootstrap`（收敛）
- `make release` + `make release_win` + `make lsp` + `make tools` + `make tools-test`
- `make test`（全矩阵零新增失败）
- 两个 `dotnet test` 项目全绿
- 文档更新（`docs/en/` 与 `docs/zh/` 同步补充 `--meta-lib` / `meta-libs` 与元编程调用动态库说明）

---

### Milestone 5（可选独立演进）：Unit B 底座切换至编译器动态库

- 将 `MetaEngine.base_meta_sources()`（~4300 行 `Bound*`/`AST`/`Token`/`ErrorCode` 源码）在发布版/pass4+ 下改为直接消费旁置的 `libemperorpenguin.penguin-lib`（`libmeta` direct 注入），仅在单体编译器（pass2/pass3/Windows）下回退源码读取。
- 收益：显著缩短每次首次 `#fun` 的 unit B 编译耗时。
- 独立立项推进，不在 M1–M4 的阻塞路径上。

---

## 4. 风险与应对

| 风险 | 影响 | 应对措施 |
|---|---|---|
| **宿主已加载库全局变量被重初始化**（如 `libemperorpenguin-std` / `libemperorpenguin` 的 `active_meta`、`verbose_level`） | 破坏宿主编译器运行状态甚至崩溃 | `penguin_jit_load_library` 通过 `dlopen(RTLD_NOLOAD)` / `GetModuleHandleA` 精确区分“已加载 (`1`)”与“新加载 (`0`)”；已加载库永久跳过 `@__penguin_lib_init_*`。 |
| **unit B 与 `.so` 各自持有一份同名全局变量** | `.so` 内全局为 `null` 或读写不同步 | unit B 中对所有 `is_lib_global` 强制发射 `external global`，绝不生成定义，保证统一寻址到 `.so` 内存。 |
| **`base_meta_sources` 与 `libemperorpenguin-std` / `libemperorpenguin` 符号重叠** | 自动加载 std 或编译 LSP/tools 时报重定义错误 | `utils.penguin` 让位给 lib 副本；`LibMetaInjector` 在 `is_unit_b` 下跳过已被 `base_meta_sources` 注册的符号；以 `make lsp` + `make tools` 作为 M2 必过门禁。 |
| **`dlopen` 找不到无 `/` 的相对路径 `.penguin-lib`** | 用户传 `--lib foo.penguin-lib` 时 JIT 加载失败 | C++ 层检查文件存在且不含 `/` 时自动补 `./` 前缀；系统库名（如 `libm.so.6`）不存在于当前目录则原样传给 `dlopen`。 |
| **动态库提前卸载导致 GC 元数据或函数指针悬空** | 编译后期 GC 扫描段错误 | Linux `dlopen` 强制加 `RTLD_NODELETE`，句柄随进程生命周期存活。 |
| **LSP 长驻进程中外部 `.penguin-lib` 重编后 `dlopen` 复用旧映像** | LSP 不重启时看到旧 `.so` 代码 | 文档明确记录此 POSIX `dlopen` 限制；如后续需要 LSP 热重载 `.penguin-lib`，可在加载前将变更文件复制到带内容哈希的临时路径再 `dlopen`。 |
| **Pass1 / Windows 构建兼容性破坏** | `dotnet test` 或 CI Windows 发布变红 | `Builtin.penguin` 与 `core_builtin.penguin` 双侧同步；`meta_stubs.c` 与 `DynlibStub.penguin` 同步更新；`penguin_jit.cpp` 严守无 `winpthread`；M1/M4 必跑 `make release_win`。 |
| **`emperor_penguin` 驱动误把 `--meta-lib` 链进最终 exe** | 产出程序多出不必要的 `DT_NEEDED` 依赖 | 驱动脚本单独解析 `--meta-lib`，仅放入 `EMITTER_ARGS`，不放入 `LIBS`；以 `MetaOnlyPenguinLib.md` 回归锁死。 |
