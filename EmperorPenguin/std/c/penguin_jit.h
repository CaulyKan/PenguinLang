#ifndef PENGUIN_JIT_H
#define PENGUIN_JIT_H

#include <stdint.h>
#include "emperor_string.h"

#ifdef __cplusplus
extern "C" {
#endif

/* Opaque handle to an LLVM ORC JIT session. */
typedef struct penguin_jit_ctx_s* penguin_jit_ctx_t;

/* Create a new JIT session. Returns NULL on failure (call _emperor_penguin_jit_get_error
 * for details). The returned context must be destroyed with _emperor_penguin_jit_destroy. */
penguin_jit_ctx_t _emperor_penguin_jit_create(void);

/* Add an LLVM IR module to the JIT session. `name` is a descriptive label
 * used for diagnostics. `ir_text` must be well-formed LLVM IR in textual form.
 * Both are PenguinLang strings (header + length; contents are read
 * length-driven, so embedded NULs survive). Returns 0 on success, non-zero on
 * failure. */
int _emperor_penguin_jit_add_module(penguin_jit_ctx_t ctx, const _emperor_string* name, const _emperor_string* ir_text);

/* Look up a symbol by name in the JIT session. Returns the function/global
 * pointer, or NULL on failure. */
void* _emperor_penguin_jit_lookup(penguin_jit_ctx_t ctx, const _emperor_string* name);

/* Destroy a JIT session and release all resources. The context pointer is
 * invalid after this call. */
void _emperor_penguin_jit_destroy(penguin_jit_ctx_t ctx);

/* Return the last error message (thread-local) as a fresh GC-allocated
 * PenguinLang string (an adopt-copy: the underlying C buffer is transient). */
_emperor_string* _emperor_penguin_jit_get_error(void);

/* Load a shared library (.penguin-lib or native .so/.dll) into the JIT
 * session and attach its symbols to MainJITDylib.
 * Returns:
 *   0  = freshly loaded into the host process and attached to this session
 *   1  = library was already loaded in the host process (e.g. compiler's
 *        DT_NEEDED, or previously loaded) and attached to this session
 *  -1  = failure (call _emperor_penguin_jit_get_error() for details)
 */
int _emperor_penguin_jit_load_library(penguin_jit_ctx_t ctx, const _emperor_string* path);

/* --- Trampolines for calling JIT-compiled functions with various signatures ---
 *
 * Each trampoline takes a raw function pointer (void*) as the first argument
 * followed by the call arguments, casts fn to the correct function-pointer
 * type, and invokes it. These are necessary because the PenguinLang side
 * cannot express arbitrary function-pointer types.
 */
int64_t _emperor_penguin_jit_call_i64_0(void* fn);
int64_t _emperor_penguin_jit_call_i64_i64(void* fn, int64_t a);
int64_t _emperor_penguin_jit_call_i64_i64_i64(void* fn, int64_t a, int64_t b);
int64_t _emperor_penguin_jit_call_i64_i64_i64_i64(void* fn, int64_t a, int64_t b, int64_t c);
void*   _emperor_penguin_jit_call_ptr_ptr(void* fn, void* a);
void*   _emperor_penguin_jit_call_ptr_ptr_ptr(void* fn, void* a, void* b);

#ifdef __cplusplus
}
#endif

#endif /* PENGUIN_JIT_H */
