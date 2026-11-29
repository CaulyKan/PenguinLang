using BabyPenguin;

namespace EmperorPenguin.Tests;

public class BoundScopeTest
{
    private static readonly Lazy<BatchResults> _batch = new(() =>
        BatchCompiler.InitBoundBatch<BoundScopeTest>());

    [Fact]
    [BatchBoundTest(@"
initial {
    let mut scope = new emperor.BoundScope(new emperor.ScopeKind.GlobalScope(), ""<global>"", ""<global>"", new Option<mut emperor.BoundScope>.none());
    let mut sym = new emperor.BoundVariableSymbol();
    sym.name = ""x"";
    scope.add_symbol(new emperor.BoundSymbol.variable(sym));
    let found = scope.lookup_symbol(""x"");
    if (found.is_some()) {
        println(""found="" + found.some.get_name());
    }
    let missing = scope.lookup_symbol(""y"");
    if (missing.is_none()) {
        println(""missing=none"");
    }
}
", "found=x\nmissing=none")]
    public void AddAndLookupSymbolTest() => _batch.Value.Assert();

    [Fact]
    [BatchBoundTest(@"
initial {
    let mut parent = new emperor.BoundScope(new emperor.ScopeKind.GlobalScope(), ""<global>"", ""<global>"", new Option<mut emperor.BoundScope>.none());
    let mut sym = new emperor.BoundVariableSymbol();
    sym.name = ""x"";
    parent.add_symbol(new emperor.BoundSymbol.variable(sym));
    let mut child = new emperor.BoundScope(new emperor.ScopeKind.FunctionScope(), ""func"", ""<global>.func"", new Option<mut emperor.BoundScope>.some(parent));
    parent.add_child(child);
    let found = child.lookup_symbol(""x"");
    if (found.is_some()) {
        println(""found_parent="" + found.some.get_name());
    }
    let local = child.lookup_symbol_local(""x"");
    if (local.is_none()) {
        println(""not_local"");
    }
}
", "found_parent=x\nnot_local")]
    public void ParentScopeLookupTest() => _batch.Value.Assert();

    [Fact]
    [BatchBoundTest(@"
initial {
    let mut scope = new emperor.BoundScope(new emperor.ScopeKind.GlobalScope(), ""<global>"", ""<global>"", new Option<mut emperor.BoundScope>.none());
    let mut type_sym = new emperor.BoundTypeSymbol(""MyClass"", ""MyClass"");
    scope.add_symbol(new emperor.BoundSymbol.type_sym(type_sym));
    let mut var_sym = new emperor.BoundVariableSymbol();
    var_sym.name = ""x"";
    scope.add_symbol(new emperor.BoundSymbol.variable(var_sym));
    let found_type = scope.lookup_type_in_scope(""MyClass"");
    if (found_type.is_some()) {
        println(""type_found="" + found_type.some.get_name());
    }
    let not_type = scope.lookup_type_in_scope(""x"");
    if (not_type.is_none()) {
        println(""x_not_type"");
    }
}
", "type_found=MyClass\nx_not_type")]
    public void LookupTypeInScopeTest() => _batch.Value.Assert();

    [Fact]
    [BatchBoundTest(@"
initial {
    let mut global_scope = new emperor.BoundScope(new emperor.ScopeKind.GlobalScope(), ""<global>"", ""<global>"", new Option<mut emperor.BoundScope>.none());
    let ns1: mut emperor.BoundScope = cast<mut emperor.BoundScope>(global_scope.add_or_merge_namespace(""Foo""));
    let mut sym1 = new emperor.BoundVariableSymbol();
    sym1.name = ""a"";
    ns1.add_symbol(new emperor.BoundSymbol.variable(sym1));
    let ns2: mut emperor.BoundScope = cast<mut emperor.BoundScope>(global_scope.add_or_merge_namespace(""Foo""));
    let mut sym2 = new emperor.BoundVariableSymbol();
    sym2.name = ""b"";
    ns2.add_symbol(new emperor.BoundSymbol.variable(sym2));
    if (cast<string>(ns1.kind) == cast<string>(ns2.kind)) {
        println(""same_scope"");
    }
    let found_a = ns1.lookup_symbol_local(""a"");
    let found_b = ns1.lookup_symbol_local(""b"");
    if (found_a.is_some() && found_b.is_some()) {
        println(""both_found"");
    }
}
", "same_scope\nboth_found")]
    public void NamespaceMergeTest() => _batch.Value.Assert();

    [Fact]
    [BatchBoundTest(@"
initial {
    let mut global_scope = new emperor.BoundScope(new emperor.ScopeKind.GlobalScope(), ""<global>"", ""<global>"", new Option<mut emperor.BoundScope>.none());
    let ns: mut emperor.BoundScope = cast<mut emperor.BoundScope>(global_scope.add_or_merge_namespace(""Foo""));
    let mut type_sym = new emperor.BoundTypeSymbol(""Bar"", ""Bar"");
    ns.add_symbol(new emperor.BoundSymbol.type_sym(type_sym));
    let parts: mut _utils.List<string> = new _utils.List<string>();
    parts.push(""Foo"");
    parts.push(""Bar"");
    let found = global_scope.resolve_qualified(parts);
    if (found.is_some()) {
        println(""resolved="" + found.some.get_name());
    }
    let bad_parts: mut _utils.List<string> = new _utils.List<string>();
    bad_parts.push(""Unknown"");
    let missing = global_scope.resolve_qualified(bad_parts);
    if (missing.is_none()) {
        println(""unresolved"");
    }
}
", "resolved=Bar\nunresolved")]
    public void ResolveQualifiedTest() => _batch.Value.Assert();

    [Fact]
    [BatchBoundTest(@"
initial {
    let mut global_scope = new emperor.BoundScope(new emperor.ScopeKind.GlobalScope(), ""<global>"", ""<global>"", new Option<mut emperor.BoundScope>.none());
    let ns: mut emperor.BoundScope = cast<mut emperor.BoundScope>(global_scope.add_or_merge_namespace(""NS""));
    let mut sym = new emperor.BoundVariableSymbol();
    sym.name = ""myvar"";
    ns.add_symbol(new emperor.BoundSymbol.variable(sym));
    println(sym.full_name);
}
", "<global>.NS.myvar")]
    public void SymbolFullNameTest() => _batch.Value.Assert();

    [Fact]
    [BatchBoundTest(@"
initial {
    let mut global_scope = new emperor.BoundScope(new emperor.ScopeKind.GlobalScope(), ""<global>"", ""<global>"", new Option<mut emperor.BoundScope>.none());
    let ns = global_scope.add_or_merge_namespace(""MyNS"");
    let found = global_scope.lookup_namespace(""MyNS"");
    if (found.is_some()) {
        println(""ns_found="" + found.some.name);
    }
    let missing = global_scope.lookup_namespace(""OtherNS"");
    if (missing.is_none()) {
        println(""ns_missing"");
    }
}
", "ns_found=MyNS\nns_missing")]
    public void LookupNamespaceTest() => _batch.Value.Assert();
}
