namespace EmperorPenguin.Tests;

public class MetaEngineHelperTest
{
    private static readonly Lazy<BatchResults> _batch = new(() =>
        BatchCompiler.InitBoundBatch<MetaEngineHelperTest>());

    [Fact]
    [BatchBoundTest(@"
initial {
    let me = new emperor.MetaEngine();
    println(""plain="" + me.meta_sanitize(""helper""));
    println(""dotted="" + me.meta_sanitize(""std.foo.bar""));
    println(""generic="" + me.meta_sanitize(""Foo<i32, string>""));
    println(""dollar="" + me.meta_sanitize(""Bag$Ls_3_1""));
    println(""empty="" + me.meta_sanitize(""""));
}
", "plain=helper\ndotted=std_foo_bar\ngeneric=Foo_i32__string_\ndollar=Bag_Ls_3_1\nempty=")]
    public void MetaSanitizeCases() => _batch.Value.Assert();

    [Fact]
    [BatchBoundTest(@"
initial {
    let me = new emperor.MetaEngine();
    println(""quoted="" + me.strip_string_quotes(""\""hello\""""));
    println(""empty_q="" + me.strip_string_quotes(""\""\""""));
    println(""single="" + me.strip_string_quotes(""\""a\""""));
    println(""short="" + me.strip_string_quotes(""x""));
    println(""empty="" + me.strip_string_quotes(""""));
}
", "quoted=hello\nempty_q=\nsingle=a\nshort=\nempty=")]
    public void StripStringQuotesCases() => _batch.Value.Assert();

    [Fact]
    [BatchBoundTest(@"
initial {
    let me = new emperor.MetaEngine();
    println(""plain="" + me.unescape_meta_string(""abc""));
    println(""quote="" + me.unescape_meta_string(""a\\\""b""));
    println(""slash="" + me.unescape_meta_string(""a\\\\b""));
    println(""unknown="" + me.unescape_meta_string(""a\\xb""));
    println(""trailing="" + me.unescape_meta_string(""abc\\""));
    let ws: string = me.unescape_meta_string(""a\\nb\\tc"");
    let sb: mut StringBuilder = new StringBuilder();
    let i: mut i64 = 0;
    while (i < string_length(ws)) {
        if (i > 0) { sb.append("",""); }
        sb.append(cast<string>(string_char_code_at(ws, i)));
        i = i + 1;
    }
    println(""ws_codes="" + sb.to_string());
}
", "plain=abc\nquote=a\"b\nslash=a\\b\nunknown=a\\xb\ntrailing=abc\\\nws_codes=97,10,98,9,99")]
    public void UnescapeMetaStringCases() => _batch.Value.Assert();

    [Fact]
    [BatchBoundTest(@"
initial {
    let me = new emperor.MetaEngine();
    println(""two="" + me.last_name_segment(""emperor.BoundType""));
    println(""three="" + me.last_name_segment(""a.b.c""));
    println(""plain="" + me.last_name_segment(""plain""));
    println(""empty="" + me.last_name_segment(""""));
}
", "two=BoundType\nthree=c\nplain=plain\nempty=")]
    public void LastNameSegmentCases() => _batch.Value.Assert();
}
