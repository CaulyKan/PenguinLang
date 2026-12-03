/* penguin_jit.cpp — LLVM ORC JIT wrapper exposing a pure C API.
 *
 * Thin wrapper around llvm::orc::LLJIT for the EmperorPenguin meta-execution
 * engine. Uses LLVM 22 APIs (Expected<ExecutorAddr>, DynamicLibrarySearchGenerator
 * in ExecutionUtils.h).
 *
 * All errors are reported via a thread-local string; no exceptions are used
 * (consistent with -fno-exceptions).
 */

#include "penguin_jit.h"

#include <llvm/ExecutionEngine/Orc/LLJIT.h>
#include <llvm/ExecutionEngine/Orc/Core.h>
#include <llvm/ExecutionEngine/Orc/ExecutionUtils.h>
#include <llvm/IRReader/IRReader.h>
#include <llvm/Support/SourceMgr.h>
#include <llvm/Support/TargetSelect.h>
#include <llvm/ExecutionEngine/Orc/ThreadSafeModule.h>

#include <memory>
#include <string>
#include <unordered_set>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#else
#include <dlfcn.h>
#include <sys/stat.h>
#endif

using namespace llvm;
using namespace llvm::orc;

/* ------------------------------------------------------------------ */
/* Internal state                                                      */
/* ------------------------------------------------------------------ */

struct penguin_jit_ctx_s {
  std::unique_ptr<LLJIT> jit;
  std::unordered_set<std::string> loaded_libs;
};

/* Thread-local buffer for the last error message. */
static thread_local std::string last_error;

/* One-shot LLVM native target initialisation. */
static bool init_llvm_once() {
  static bool initialised = false;
  static bool success = false;
  if (!initialised) {
    initialised = true;
    InitializeNativeTarget();
    InitializeNativeTargetAsmPrinter();
    InitializeNativeTargetAsmParser();
    success = true;
  }
  return success;
}

/* ------------------------------------------------------------------ */
/* Public API                                                          */
/* ------------------------------------------------------------------ */

penguin_jit_ctx_t _emperor_penguin_jit_create(void) {
  init_llvm_once();

  auto J = LLJITBuilder().create();
  if (!J) {
    last_error = "LLJITBuilder::create: " + toString(J.takeError());
    return nullptr;
  }

  auto ctx = std::make_unique<penguin_jit_ctx_s>();
  ctx->jit = std::move(*J);

  /* Attach host-process symbol resolution so JIT'd code can call host
   * functions (e.g. _emperor_println, _emperor_alloc_impl, host_test_fn). */
  JITDylib &JD = ctx->jit->getMainJITDylib();
  const DataLayout &DL = ctx->jit->getDataLayout();
  char GlobalPrefix = DL.getGlobalPrefix();

  auto G = DynamicLibrarySearchGenerator::GetForCurrentProcess(GlobalPrefix);
  if (!G) {
    last_error = "DynamicLibrarySearchGenerator::GetForCurrentProcess: "
               + toString(G.takeError());
    /* Return the context anyway — host resolution will simply be missing,
     * and the caller can still JIT-compile self-contained modules. */
  } else {
    JD.addGenerator(std::move(*G));
  }

  return ctx.release();
}

/* R6-2 (P2): return true iff `fname` belongs to the compiler/stdlib Penguin
 * symbol namespaces that are safe to resolve against host-exported machine code
 * when present in the process's dynamic symbol table. Restricting stripping to
 * these prefixes (and explicitly excluding JIT entry/stub/init/trampoline names)
 * guarantees we NEVER strip a user #fun whose bare name happens to match a
 * libc symbol such as `time`, `log`, `abs`, `sin`, `div`, `free`, or `exit`. */
static bool should_strip_host_symbol(StringRef fname) {
  if (fname.starts_with("__meta_entry_") ||
      fname.starts_with("__stub_") ||
      fname.starts_with("__penguin_lib_init_") ||
      fname.starts_with("__penguin_local_init_") ||
      fname.starts_with("__specializing_") ||
      fname.starts_with("_template_") ||
      fname.starts_with("__unique_name_")) {
    return false;
  }
  return fname.starts_with("emperor_") ||
         fname.starts_with("_utils_") ||
         fname.starts_with("__builtin_") ||
         fname.starts_with("std_io_");
}

/* Probe whether `fname` is already exported by the host process (or an already
 * loaded RTLD_GLOBAL library on POSIX), matching GetForCurrentProcess(). */
static bool host_exports_symbol(const std::string &fname) {
#ifdef _WIN32
  HMODULE self = GetModuleHandleA(nullptr);
  return self != nullptr && GetProcAddress(self, fname.c_str()) != nullptr;
#else
  return dlsym(RTLD_DEFAULT, fname.c_str()) != nullptr;
#endif
}

int _emperor_penguin_jit_add_module(penguin_jit_ctx_t ctx,
                           const _emperor_string *name,
                           const _emperor_string *ir_text) {
  if (!ctx) {
    last_error = "penguin_jit_add_module: null context";
    return 1;
  }
  if (!name || !ir_text) {
    last_error = "penguin_jit_add_module: null string argument";
    return 1;
  }

  /* Each module gets its own LLVMContext for thread safety. StringRef is
   * length-driven, so IR text with embedded NULs parses intact. */
  auto Ctx = std::make_unique<LLVMContext>();

  SMDiagnostic Err;
  auto M = parseIR(*MemoryBuffer::getMemBuffer(
                       StringRef(ir_text->data, (size_t)ir_text->length),
                       StringRef(name->data, (size_t)name->length)),
                   Err, *Ctx);
  if (!M) {
    last_error = "parseIR: " + Err.getMessage().str();
    return 1;
  }

  /* R6-2 (P2): Strip bodies of non-local compiler/stdlib functions that are
   * already exported by the host process (converting them into external
   * declarations resolved via DynamicLibrarySearchGenerator::GetForCurrentProcess)
   * so ORC does not recompile ~98% of unit B from scratch on every compile.
   *
   * Remaining definitions are marked WeakAnyLinkage so adding multiple unit-B
   * modules to the same JITDylib does not error with "duplicate definition".
   * Globals are never stripped (R4 already manages lib globals as external). */
  for (auto &F : *M) {
    if (F.isDeclaration()) {
      continue;
    }
    if (!F.hasLocalLinkage() && should_strip_host_symbol(F.getName())) {
      std::string fname = F.getName().str();
      if (host_exports_symbol(fname)) {
        F.deleteBody();
        F.setComdat(nullptr);
        F.setPersonalityFn(nullptr);
        F.setLinkage(GlobalValue::ExternalLinkage);
        continue;
      }
    }
    F.setLinkage(GlobalValue::WeakAnyLinkage);
  }
  for (auto &G : M->globals()) {
    if (!G.isDeclaration()) {
      G.setLinkage(GlobalValue::WeakAnyLinkage);
    }
  }

  ThreadSafeModule TSM(std::move(M), std::move(Ctx));

  auto E = ctx->jit->addIRModule(std::move(TSM));
  if (E) {
    last_error = "addIRModule: " + toString(std::move(E));
    return 1;
  }

  return 0;
}

void *_emperor_penguin_jit_lookup(penguin_jit_ctx_t ctx, const _emperor_string *name) {
  if (!ctx) {
    last_error = "penguin_jit_lookup: null context";
    return nullptr;
  }
  if (!name) {
    last_error = "penguin_jit_lookup: null name";
    return nullptr;
  }

  auto S = ctx->jit->lookup(std::string(name->data, (size_t)name->length));
  if (!S) {
    last_error = "lookup: " + toString(S.takeError());
    return nullptr;
  }

  /* LLVM 22: lookup() returns Expected<ExecutorAddr>.
   * ExecutorAddr::getValue() returns uint64_t. */
  return reinterpret_cast<void *>(
      static_cast<uintptr_t>(S->getValue()));
}

void _emperor_penguin_jit_destroy(penguin_jit_ctx_t ctx) {
  delete ctx;
}

_emperor_string *_emperor_penguin_jit_get_error(void) {
  /* Adopt-copy: last_error may be overwritten by the very next JIT call, and
   * c_str() hands out a pointer into that transient buffer — the caller gets
   * a stable GC-allocated PenguinLang string instead. */
  return _emperor_string_adopt_cstring(last_error.c_str());
}

int _emperor_penguin_jit_load_library(penguin_jit_ctx_t ctx,
                                      const _emperor_string *path) {
  if (!ctx) {
    last_error = "penguin_jit_load_library: null context";
    return -1;
  }
  if (!path || path->length <= 0) {
    last_error = "penguin_jit_load_library: null or empty path";
    return -1;
  }

  std::string resolved(path->data, (size_t)path->length);

#ifdef _WIN32
  /* If the caller passed a bare filename that exists in the current directory,
   * prefix with ".\" so loading resolves the local file while leaving bare
   * system DLL names untouched. */
  if (resolved.find('/') == std::string::npos &&
      resolved.find('\\') == std::string::npos &&
      resolved.find(':') == std::string::npos) {
    DWORD attr = GetFileAttributesA(resolved.c_str());
    if (attr != INVALID_FILE_ATTRIBUTES &&
        !(attr & FILE_ATTRIBUTE_DIRECTORY)) {
      resolved = ".\\" + resolved;
    }
  }

  HMODULE existing = GetModuleHandleA(resolved.c_str());
  bool already_loaded = (existing != nullptr) ||
                        (ctx->loaded_libs.find(resolved) != ctx->loaded_libs.end());

  if (ctx->loaded_libs.find(resolved) == ctx->loaded_libs.end()) {
    JITDylib &JD = ctx->jit->getMainJITDylib();
    char GlobalPrefix = ctx->jit->getDataLayout().getGlobalPrefix();
    auto G = DynamicLibrarySearchGenerator::Load(resolved.c_str(), GlobalPrefix);
    if (!G) {
      last_error = "DynamicLibrarySearchGenerator::Load('" + resolved + "'): "
                 + toString(G.takeError());
      return -1;
    }
    JD.addGenerator(std::move(*G));
    ctx->loaded_libs.insert(resolved);
  }

  return already_loaded ? 1 : 0;
#else
  /* If the caller passed a bare filename that exists in the current directory,
   * prefix with "./" so dlopen loads the local file instead of searching
   * LD_LIBRARY_PATH, while leaving bare system sonames (e.g. libm.so.6) intact. */
  if (resolved.find('/') == std::string::npos) {
    struct stat st;
    if (stat(resolved.c_str(), &st) == 0 && !S_ISDIR(st.st_mode)) {
      resolved = "./" + resolved;
    }
  }

  void *existing = dlopen(resolved.c_str(), RTLD_NOLOAD | RTLD_NOW);
  bool matched_by_soname = false;
  if (existing == nullptr) {
    /* Also probe by basename (SONAME): e.g. a released/bootstrap compiler
     * links pass4.d/libemperorpenguin.penguin-lib (SONAME = basename) and then
     * compiles pass5 against pass5.d/libemperorpenguin.penguin-lib (different
     * inode, identical SONAME). Loading a second copy would clash with host
     * globals and re-run lib init over live compiler state. */
    size_t slash = resolved.rfind('/');
    if (slash != std::string::npos && slash + 1 < resolved.size()) {
      std::string base = resolved.substr(slash + 1);
      existing = dlopen(base.c_str(), RTLD_NOLOAD | RTLD_NOW);
      if (existing != nullptr) {
        matched_by_soname = true;
      }
    }
  }
  if (existing != nullptr) {
    dlclose(existing);
  } else {
    void *h = dlopen(resolved.c_str(), RTLD_NOW | RTLD_GLOBAL | RTLD_NODELETE);
    if (!h) {
      const char *err = dlerror();
      last_error = "dlopen('" + resolved + "'): "
                 + (err ? std::string(err) : std::string("unknown error"));
      return -1;
    }
  }

  if (matched_by_soname) {
    /* Already resident in the host process's global symbol scope (DT_NEEDED
     * or RTLD_GLOBAL); GetForCurrentProcess() already resolves its symbols. */
    ctx->loaded_libs.insert(resolved);
    return 1;
  }

  if (ctx->loaded_libs.find(resolved) == ctx->loaded_libs.end()) {
    JITDylib &JD = ctx->jit->getMainJITDylib();
    char GlobalPrefix = ctx->jit->getDataLayout().getGlobalPrefix();
    auto G = DynamicLibrarySearchGenerator::Load(resolved.c_str(), GlobalPrefix);
    if (!G) {
      last_error = "DynamicLibrarySearchGenerator::Load('" + resolved + "'): "
                 + toString(G.takeError());
      return -1;
    }
    JD.addGenerator(std::move(*G));
    ctx->loaded_libs.insert(resolved);
  }

  return existing != nullptr ? 1 : 0;
#endif
}

/* ------------------------------------------------------------------ */
/* Trampolines                                                         */
/* ------------------------------------------------------------------ */

extern "C" int64_t _emperor_penguin_jit_call_i64_0(void *fn) {
  return reinterpret_cast<int64_t (*)()>(fn)();
}

extern "C" int64_t _emperor_penguin_jit_call_i64_i64(void *fn, int64_t a) {
  return reinterpret_cast<int64_t (*)(int64_t)>(fn)(a);
}

extern "C" int64_t _emperor_penguin_jit_call_i64_i64_i64(void *fn,
                                                int64_t a,
                                                int64_t b) {
  return reinterpret_cast<int64_t (*)(int64_t, int64_t)>(fn)(a, b);
}

extern "C" int64_t _emperor_penguin_jit_call_i64_i64_i64_i64(void *fn,
                                                    int64_t a,
                                                    int64_t b,
                                                    int64_t c) {
  return reinterpret_cast<int64_t (*)(int64_t, int64_t, int64_t)>(fn)(a, b, c);
}

extern "C" void *_emperor_penguin_jit_call_ptr_ptr(void *fn, void *a) {
  return reinterpret_cast<void *(*)(void *)>(fn)(a);
}

extern "C" void *_emperor_penguin_jit_call_ptr_ptr_ptr(void *fn, void *a, void *b) {
  return reinterpret_cast<void *(*)(void *, void *)>(fn)(a, b);
}
