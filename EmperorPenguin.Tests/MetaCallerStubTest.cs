namespace EmperorPenguin.Tests;

public class MetaCallerStubTest
{
    private static readonly Lazy<BatchResults> _batch = new(() =>
        BatchCompiler.InitBoundBatch<MetaCallerStubTest>());

    [Fact]
    [BatchBoundTest(@"
initial {
    println(""i8="" + emperor.llvm_type_for_param(""i64"", ""i8""));
    println(""u8="" + emperor.llvm_type_for_param(""i64"", ""u8""));
    println(""i16="" + emperor.llvm_type_for_param(""i64"", ""i16""));
    println(""u16="" + emperor.llvm_type_for_param(""i64"", ""u16""));
    println(""i32="" + emperor.llvm_type_for_param(""i64"", ""i32""));
    println(""u32="" + emperor.llvm_type_for_param(""i64"", ""u32""));
    println(""char="" + emperor.llvm_type_for_param(""i64"", ""char""));
    println(""i64="" + emperor.llvm_type_for_param(""i64"", ""i64""));
    println(""u64="" + emperor.llvm_type_for_param(""i64"", ""u64""));
    println(""i64_bare="" + emperor.llvm_type_for_param(""i64"", """"));
    println(""bool="" + emperor.llvm_type_for_param(""bool"", ""bool""));
    println(""float="" + emperor.llvm_type_for_param(""double"", ""float""));
    println(""f32="" + emperor.llvm_type_for_param(""double"", ""f32""));
    println(""double="" + emperor.llvm_type_for_param(""double"", ""double""));
    println(""f64="" + emperor.llvm_type_for_param(""double"", ""f64""));
    println(""type="" + emperor.llvm_type_for_param(""type"", """"));
    println(""string="" + emperor.llvm_type_for_param(""string"", ""string""));
    println(""uast="" + emperor.llvm_type_for_param(""unstructured_ast"", """"));
    println(""ast="" + emperor.llvm_type_for_param(""ast"", """"));
    println(""obj_typed="" + emperor.llvm_type_for_param(""object"", ""StringBuilder""));
    println(""obj_untyped="" + emperor.llvm_type_for_param(""object"", """"));
}
",
"i8=i8\nu8=i8\ni16=i16\nu16=i16\ni32=i32\nu32=i32\nchar=i32\ni64=i64\nu64=i64\ni64_bare=i64\nbool=i8\nfloat=float\nf32=float\ndouble=double\nf64=double\ntype=ptr\nstring=ptr\nuast=ptr\nast=i64\nobj_typed=ptr\nobj_untyped=i64")]
    public void ParamTypeMappingCases() => _batch.Value.Assert();

    [Fact]
    [BatchBoundTest(@"
fun emit_lines(text: string) {
    let pos: mut i64 = 0;
    let n: i64 = string_length(text);
    while (pos < n) {
        let nl: i64 = string_find_from(text, ""\n"", pos);
        if (nl < 0) {
            println(string_substring(text, pos, n - pos));
            pos = n;
        } else {
            println(string_substring(text, pos, nl - pos));
            pos = nl + 1;
        }
    }
}
initial {
    let mut s1 = new emperor.StubSpec(""add_mix"", emperor.stub_ret_for_type(""i64""));
    s1.parameters.push(emperor.stub_param_from_kind(""i64"", ""i64"", 10));
    s1.parameters.push(emperor.stub_param_from_kind(""i64"", ""i32"", 20));
    s1.parameters.push(emperor.stub_param_from_kind(""bool"", ""bool"", 1));
    emit_lines(emperor.emit_stub_ir(s1, ""__stub_add_mix_0""));

    let mut s2 = new emperor.StubSpec(""ret_i32"", emperor.stub_ret_for_type(""i32""));
    s2.parameters.push(emperor.stub_param_from_kind(""i64"", ""i8"", -3));
    emit_lines(emperor.emit_stub_ir(s2, ""__stub_ret_i32_1""));

    let mut s3 = new emperor.StubSpec(""ret_bool"", emperor.stub_ret_for_type(""bool""));
    emit_lines(emperor.emit_stub_ir(s3, ""__stub_ret_bool_2""));

    let mut s4 = new emperor.StubSpec(""ret_void"", emperor.stub_ret_for_type(""void""));
    s4.parameters.push(emperor.stub_param_from_kind(""i64"", ""char"", 65));
    emit_lines(emperor.emit_stub_ir(s4, ""__stub_ret_void_3""));
}
",
"declare i64 @add_mix(i64, i32, i8)\n" +
"define i64 @__stub_add_mix_0() {\n" +
"  %r = call i64 @add_mix(i64 10, i32 20, i8 1)\n" +
"  ret i64 %r\n" +
"}\n" +
"declare i32 @ret_i32(i8)\n" +
"define i64 @__stub_ret_i32_1() {\n" +
"  %r = call i32 @ret_i32(i8 -3)\n" +
"  %r64 = sext i32 %r to i64\n" +
"  ret i64 %r64\n" +
"}\n" +
"declare i8 @ret_bool()\n" +
"define i64 @__stub_ret_bool_2() {\n" +
"  %r = call i8 @ret_bool()\n" +
"  %r64 = zext i8 %r to i64\n" +
"  ret i64 %r64\n" +
"}\n" +
"declare void @ret_void(i32)\n" +
"define i64 @__stub_ret_void_3() {\n" +
"  call void @ret_void(i32 65)\n" +
"  ret i64 0\n" +
"}")]
    public void EmitStubIntBoolVoidCases() => _batch.Value.Assert();

    [Fact]
    [BatchBoundTest(@"
fun emit_lines(text: string) {
    let pos: mut i64 = 0;
    let n: i64 = string_length(text);
    while (pos < n) {
        let nl: i64 = string_find_from(text, ""\n"", pos);
        if (nl < 0) {
            println(string_substring(text, pos, n - pos));
            pos = n;
        } else {
            println(string_substring(text, pos, nl - pos));
            pos = nl + 1;
        }
    }
}
initial {
    let mut sd = new emperor.StubSpec(""scale_d"", emperor.stub_ret_for_type(""double""));
    sd.parameters.push(emperor.stub_param_from_kind(""double"", ""double"", 3));
    emit_lines(emperor.emit_stub_ir(sd, ""__stub_scale_d_0""));

    let mut sf = new emperor.StubSpec(""scale_f"", emperor.stub_ret_for_type(""float""));
    sf.parameters.push(emperor.stub_param_from_kind(""double"", ""float"", 4));
    emit_lines(emperor.emit_stub_ir(sf, ""__stub_scale_f_1""));
}
",
"declare double @emperor_penguin_meta_get_double_value(i64)\n" +
"declare i64 @emperor_penguin_meta_register_double(double)\n" +
"declare double @scale_d(double)\n" +
"define i64 @__stub_scale_d_0() {\n" +
"  %dbl0 = call double @emperor_penguin_meta_get_double_value(i64 3)\n" +
"  %r = call double @scale_d(double %dbl0)\n" +
"  %h = call i64 @emperor_penguin_meta_register_double(double %r)\n" +
"  ret i64 %h\n" +
"}\n" +
"declare double @emperor_penguin_meta_get_double_value(i64)\n" +
"declare i64 @emperor_penguin_meta_register_double(double)\n" +
"declare float @scale_f(float)\n" +
"define i64 @__stub_scale_f_1() {\n" +
"  %dbl0 = call double @emperor_penguin_meta_get_double_value(i64 4)\n" +
"  %flt0 = fptrunc double %dbl0 to float\n" +
"  %r = call float @scale_f(float %flt0)\n" +
"  %rd = fpext float %r to double\n" +
"  %h = call i64 @emperor_penguin_meta_register_double(double %rd)\n" +
"  ret i64 %h\n" +
"}")]
    public void EmitStubFloatAndDoubleCases() => _batch.Value.Assert();

    [Fact]
    [BatchBoundTest(@"
fun emit_lines(text: string) {
    let pos: mut i64 = 0;
    let n: i64 = string_length(text);
    while (pos < n) {
        let nl: i64 = string_find_from(text, ""\n"", pos);
        if (nl < 0) {
            println(string_substring(text, pos, n - pos));
            pos = n;
        } else {
            println(string_substring(text, pos, nl - pos));
            pos = nl + 1;
        }
    }
}
initial {
    let mut st = new emperor.StubSpec(""__meta_entry_std_pick"", emperor.stub_ret_for_type(""type""));
    st.parameters.push(emperor.stub_param_from_kind(""type"", """", 2));
    emit_lines(emperor.emit_stub_ir(st, ""__stub_std_pick_0""));

    let mut ss = new emperor.StubSpec(""fmt_name"", emperor.stub_ret_for_type(""string""));
    ss.parameters.push(emperor.stub_param_from_kind(""string"", ""string"", 5));
    emit_lines(emperor.emit_stub_ir(ss, ""__stub_fmt_name_1""));

    let mut so = new emperor.StubSpec(""clone_sb"", emperor.stub_ret_for_type(""StringBuilder""));
    so.parameters.push(emperor.stub_param_from_kind(""object"", ""StringBuilder"", 7));
    emit_lines(emperor.emit_stub_ir(so, ""__stub_clone_sb_2""));
}
",
"declare ptr @emperor_penguin_meta_get_type(i64)\n" +
"declare i64 @emperor_penguin_meta_register_type(ptr)\n" +
"declare ptr @__meta_entry_std_pick(ptr)\n" +
"define i64 @__stub_std_pick_0() {\n" +
"  %bt0 = call ptr @emperor_penguin_meta_get_type(i64 2)\n" +
"  %r = call ptr @__meta_entry_std_pick(ptr %bt0)\n" +
"  %h = call i64 @emperor_penguin_meta_register_type(ptr %r)\n" +
"  ret i64 %h\n" +
"}\n" +
"declare ptr @emperor_penguin_meta_get_string_value(i64)\n" +
"declare i64 @emperor_penguin_meta_register_string(ptr)\n" +
"declare ptr @fmt_name(ptr)\n" +
"define i64 @__stub_fmt_name_1() {\n" +
"  %str0 = call ptr @emperor_penguin_meta_get_string_value(i64 5)\n" +
"  %r = call ptr @fmt_name(ptr %str0)\n" +
"  %h = call i64 @emperor_penguin_meta_register_string(ptr %r)\n" +
"  ret i64 %h\n" +
"}\n" +
"declare ptr @emperor_penguin_meta_get_object(i64)\n" +
"declare i64 @emperor_penguin_meta_register_object(ptr)\n" +
"declare ptr @clone_sb(ptr)\n" +
"define i64 @__stub_clone_sb_2() {\n" +
"  %obj0 = call ptr @emperor_penguin_meta_get_object(i64 7)\n" +
"  %r = call ptr @clone_sb(ptr %obj0)\n" +
"  %h = call i64 @emperor_penguin_meta_register_object(ptr %r)\n" +
"  ret i64 %h\n" +
"}")]
    public void EmitStubRefAndHandleCases() => _batch.Value.Assert();
}
