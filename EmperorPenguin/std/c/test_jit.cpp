/* test_jit.cpp — Smoke test for libpenguin_jit (LLVM ORC JIT C wrapper).
 *
 * Verifies:
 *   1. JIT context creation
 *   2. IR module addition (+ parseIR)
 *   3. Symbol lookup and function call
 *   4. Host-symbol resolution via DynamicLibrarySearchGenerator
 *   5. _emperor_penguin_jit_load_library: missing/invalid path -> -1 with error
 *   6. (when argv[1] is supplied) _emperor_penguin_jit_load_library:
 *        - first load -> 0 (freshly loaded)
 *        - second load in same ctx -> 1 (already loaded)
 *        - load in a second fresh ctx -> 1 (already loaded in host process)
 *        - JIT IR calling @jit_ext_mul_add(4, 2) from the loaded .so -> 42
 */

#include "penguin_jit.h"

#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>

extern "C" void _emperor_gc_init(void *stack_bottom);

/* A host function that the JIT'd code will resolve at runtime. */
extern "C" int host_test_fn(int x) {
  return x + 100;
}

/* R6-2 (P2) test symbols:
 *   emperor_jit_strip_test_host_fn — matches the strippable `emperor_` prefix
 *     and is exported by the host, so a duplicate define in JIT IR must be
 *     stripped and resolve to THIS host implementation (777).
 *   bare_collision_guard — bare non-prefixed symbol exported by the host;
 *     a JIT IR define with the same name must NOT be stripped (must return
 *     its own body's 42, proving libc-like bare #fun names are never clobbered). */
extern "C" int64_t emperor_jit_strip_test_host_fn(void) {
  return 777;
}
extern "C" int64_t bare_collision_guard(void) {
  return 999;
}

/* Hand-rolled PenguinLang string (the JIT wrapper only reads data/length). */
static _emperor_string *make_str(const char *s) {
  size_t len = std::strlen(s);
  auto *p = (_emperor_string *)std::calloc(1, 16 + len + 1);
  p->length = (int64_t)len;
  std::memcpy(p->data, s, len);
  return p;
}

int main(int argc, char **argv) {
  int stack_anchor = 0;
  _emperor_gc_init(&stack_anchor);

  /* 1. Create JIT context */
  auto ctx = _emperor_penguin_jit_create();
  if (!ctx) {
    auto *err = _emperor_penguin_jit_get_error();
    std::printf("FAIL create: %s\n", err ? err->data : "?");
    return 1;
  }

  /* 2. Add an IR module with two functions:
   *      test_fn   — self-contained, returns 42
   *      test_host — calls host_test_fn(5), expects 105 */
  const char *ir =
    "define i32 @test_fn() { ret i32 42 }\n"
    "declare i32 @host_test_fn(i32)\n"
    "define i32 @test_host() { %r = call i32 @host_test_fn(i32 5)\n"
    "  ret i32 %r }\n";

  if (_emperor_penguin_jit_add_module(ctx, make_str("test"), make_str(ir)) != 0) {
    auto *err = _emperor_penguin_jit_get_error();
    std::printf("FAIL add_module: %s\n", err ? err->data : "?");
    return 1;
  }

  /* 3. Look up and call test_fn — expect 42 */
  using int_fn = int (*)();
  auto fn = reinterpret_cast<int_fn>(_emperor_penguin_jit_lookup(ctx, make_str("test_fn")));
  if (!fn) {
    auto *err = _emperor_penguin_jit_get_error();
    std::printf("FAIL lookup test_fn: %s\n", err ? err->data : "?");
    return 1;
  }
  int r1 = fn();
  if (r1 != 42) {
    std::printf("FAIL jit-call got %d, expected 42\n", r1);
    return 1;
  }

  /* 4. Look up and call test_host — expect 105 */
  auto fh = reinterpret_cast<int_fn>(_emperor_penguin_jit_lookup(ctx, make_str("test_host")));
  if (!fh) {
    auto *err = _emperor_penguin_jit_get_error();
    std::printf("FAIL lookup test_host: %s\n", err ? err->data : "?");
    return 1;
  }
  int r2 = fh();
  if (r2 != 105) {
    std::printf("FAIL host-resolve got %d, expected 105\n", r2);
    return 1;
  }

  /* 4b. R6-2 (P2) host-exported symbol body stripping + bare-name safety guard */
  const char *strip_ir =
    "define i64 @emperor_jit_strip_test_host_fn() { ret i64 111 }\n"
    "define i64 @call_stripped_host() {\n"
    "  %r = call i64 @emperor_jit_strip_test_host_fn()\n"
    "  ret i64 %r\n"
    "}\n"
    "define i64 @bare_collision_guard() { ret i64 42 }\n"
    "define i64 @call_bare_guard() {\n"
    "  %r = call i64 @bare_collision_guard()\n"
    "  ret i64 %r\n"
    "}\n";
  if (_emperor_penguin_jit_add_module(ctx, make_str("test_strip"), make_str(strip_ir)) != 0) {
    auto *err = _emperor_penguin_jit_get_error();
    std::printf("FAIL add_module(test_strip): %s\n", err ? err->data : "?");
    return 1;
  }
  void *strip_fn = _emperor_penguin_jit_lookup(ctx, make_str("call_stripped_host"));
  if (!strip_fn) {
    auto *err = _emperor_penguin_jit_get_error();
    std::printf("FAIL lookup call_stripped_host: %s\n", err ? err->data : "?");
    return 1;
  }
  int64_t r_strip = _emperor_penguin_jit_call_i64_0(strip_fn);
  if (r_strip != 777) {
    std::printf("FAIL strip-host got %lld, expected 777\n", (long long)r_strip);
    return 1;
  }
  void *bare_fn = _emperor_penguin_jit_lookup(ctx, make_str("call_bare_guard"));
  if (!bare_fn) {
    auto *err = _emperor_penguin_jit_get_error();
    std::printf("FAIL lookup call_bare_guard: %s\n", err ? err->data : "?");
    return 1;
  }
  int64_t r_bare = _emperor_penguin_jit_call_i64_0(bare_fn);
  if (r_bare != 42) {
    std::printf("FAIL bare-guard got %lld, expected 42\n", (long long)r_bare);
    return 1;
  }
  std::printf("PASS jit-host-strip (stripped=%lld, bare_guard=%lld)\n",
              (long long)r_strip, (long long)r_bare);

  /* 5. Load nonexistent library — expect -1 and non-empty error */
  int rc_null = _emperor_penguin_jit_load_library(ctx, nullptr);
  if (rc_null != -1) {
    std::printf("FAIL load_library(null) got %d, expected -1\n", rc_null);
    return 1;
  }
  int rc_empty = _emperor_penguin_jit_load_library(ctx, make_str(""));
  if (rc_empty != -1) {
    std::printf("FAIL load_library(\"\") got %d, expected -1\n", rc_empty);
    return 1;
  }
  int rc_missing = _emperor_penguin_jit_load_library(
      ctx, make_str("/nonexistent/penguin_jit_missing_lib.so"));
  if (rc_missing != -1) {
    std::printf("FAIL load_library(missing) got %d, expected -1\n", rc_missing);
    return 1;
  }
  auto *missing_err = _emperor_penguin_jit_get_error();
  if (!missing_err || missing_err->length <= 0) {
    std::printf("FAIL load_library(missing) left empty error\n");
    return 1;
  }
  std::printf("PASS jit-load-missing (rc=%d, err=%s)\n",
              rc_missing, missing_err->data);

  /* 6. Dynamic library loading test when a sample .so path is passed */
  if (argc >= 2) {
    const char *so_path = argv[1];

    int rc_first = _emperor_penguin_jit_load_library(ctx, make_str(so_path));
    if (rc_first != 0) {
      auto *err = _emperor_penguin_jit_get_error();
      std::printf("FAIL load_library first got %d, expected 0 (err=%s)\n",
                  rc_first, err ? err->data : "?");
      return 1;
    }

    int rc_second = _emperor_penguin_jit_load_library(ctx, make_str(so_path));
    if (rc_second != 1) {
      auto *err = _emperor_penguin_jit_get_error();
      std::printf("FAIL load_library second got %d, expected 1 (err=%s)\n",
                  rc_second, err ? err->data : "?");
      return 1;
    }

    /* Destroy ctx and verify a second fresh JIT context sees the library as
     * already loaded in the host process (returns 1) and can call into it. */
    _emperor_penguin_jit_destroy(ctx);
    ctx = nullptr;

    auto ctx2 = _emperor_penguin_jit_create();
    if (!ctx2) {
      auto *err = _emperor_penguin_jit_get_error();
      std::printf("FAIL create ctx2: %s\n", err ? err->data : "?");
      return 1;
    }

    int rc_ctx2 = _emperor_penguin_jit_load_library(ctx2, make_str(so_path));
    if (rc_ctx2 != 1) {
      auto *err = _emperor_penguin_jit_get_error();
      std::printf("FAIL load_library ctx2 got %d, expected 1 (err=%s)\n",
                  rc_ctx2, err ? err->data : "?");
      _emperor_penguin_jit_destroy(ctx2);
      return 1;
    }

    const char *ext_ir =
      "declare i64 @jit_ext_mul_add(i64, i64)\n"
      "define i64 @test_ext_call() {\n"
      "  %r = call i64 @jit_ext_mul_add(i64 4, i64 2)\n"
      "  ret i64 %r\n"
      "}\n";

    if (_emperor_penguin_jit_add_module(ctx2, make_str("test_ext"), make_str(ext_ir)) != 0) {
      auto *err = _emperor_penguin_jit_get_error();
      std::printf("FAIL add_module(test_ext): %s\n", err ? err->data : "?");
      _emperor_penguin_jit_destroy(ctx2);
      return 1;
    }

    void *ext_fn = _emperor_penguin_jit_lookup(ctx2, make_str("test_ext_call"));
    if (!ext_fn) {
      auto *err = _emperor_penguin_jit_get_error();
      std::printf("FAIL lookup test_ext_call: %s\n", err ? err->data : "?");
      _emperor_penguin_jit_destroy(ctx2);
      return 1;
    }

    int64_t ext_res = _emperor_penguin_jit_call_i64_0(ext_fn);
    if (ext_res != 42) {
      std::printf("FAIL ext-call got %lld, expected 42\n", (long long)ext_res);
      _emperor_penguin_jit_destroy(ctx2);
      return 1;
    }

    _emperor_penguin_jit_destroy(ctx2);
    std::printf("PASS jit-load-library (first=%d, second=%d, ctx2=%d, call=%lld)\n",
                rc_first, rc_second, rc_ctx2, (long long)ext_res);
  } else {
    _emperor_penguin_jit_destroy(ctx);
    std::printf("SKIP jit-load-library (no sample .so argument)\n");
  }

  std::printf("PASS jit-smoke\n");
  return 0;
}
