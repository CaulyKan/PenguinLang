using System.Reflection;
using BabyPenguin.Parser;

namespace BabyPenguin
{
    public partial class SemanticModel
    {
        public List<MergedNamespace> Namespaces { get; } = [];
        public IEnumerable<Namespace> AllNamespaces => Namespaces.SelectMany(n => n.Namespaces);
        public IEnumerable<ClassNode> Classes => FindAll(s => s is ClassNode).Cast<ClassNode>();
        public IEnumerable<InterfaceNode> Interfaces => FindAll(s => s is InterfaceNode).Cast<InterfaceNode>();
        public IEnumerable<SemanticNode.EnumNode> Enums => FindAll(s => s is SemanticNode.EnumNode).Cast<SemanticNode.EnumNode>();
        public IEnumerable<ITypeNode> Types => FindAll(s => s is ITypeNode).Cast<ITypeNode>();
        public ErrorReporter Reporter { get; } = new ErrorReporter();
        public IEnumerable<ISymbol> Symbols => FindAll(s => s is ISymbolContainer).Cast<ISymbolContainer>().SelectMany(c => c.Symbols);
        public List<ISemanticPass> Passes { get; }
        public MergedNamespace BuiltinNamespace => Namespaces.Find(n => n.Name == "__builtin") ?? throw new BabyPenguinException("Builtin namespace not found.", SourceLocation.Empty(), code: ErrorCode.E_BUILTIN_MISSING);

        public BasicTypeNodes BasicTypeNodes { get; }

        // === Native array type cache ===
        // One ArrayTypeNode per (element type node, element mutability), so
        // `array<i32>` is a single node everywhere and ArrayType identity
        // checks (same node => cast-compatible) hold. `array<mut T>` and
        // `array<T>` are DIFFERENT types (F3-A); the explicit `!mut T`
        // spelling folds into the bare one (same immutable element view).
        private readonly Dictionary<string, ArrayTypeNode> _arrayTypeNodes = [];

        public ArrayTypeNode GetArrayTypeNode(ITypeNode elementNode)
            => GetArrayTypeNode(elementNode, Mutability.Auto);

        public ArrayTypeNode GetArrayTypeNode(ITypeNode elementNode, Mutability elementMutability)
        {
            var prefix = elementMutability == Mutability.Mutable ? "mut " : "";
            var key = prefix + elementNode.FullName();
            if (_arrayTypeNodes.TryGetValue(key, out var existing))
                return existing;
            var node = new ArrayTypeNode(this, elementNode, elementMutability);
            _arrayTypeNodes[key] = node;
            return node;
        }

        /// <summary>
        /// Implicit wire nets: a `mut` variable used as a connect source
        /// (connect(x, f.in)) gets a hidden _Fanout hub; every assignment to
        /// the variable also writes the hub so connected inputs observe the
        /// new value. Populated by the syntax-rewriting pass (before any body
        /// binding), consumed by connect and assignment compilation.
        /// </summary>
        public Dictionary<ISymbol, ISymbol> VariableNets { get; } = [];

        /// <summary>Counter for hidden hub symbol names (__net_&lt;n&gt;_x).</summary>
        public int VariableNetCounter { get; set; }

        /// <summary>
        /// Resolve a bundled data file (Builtin.penguin / Utils.penguin): env
        /// override first, then the assembly directory, the app base
        /// directory and the cwd. AppContext.BaseDirectory is the one that
        /// keeps working when the assembly runs from a .NET single-file
        /// bundle, where Assembly.Location is the empty string.
        /// </summary>
        internal static string ResolveDataFile(string envVariable, string fileName, bool required)
        {
            var envPath = Environment.GetEnvironmentVariable(envVariable);
            if (!string.IsNullOrEmpty(envPath))
                return Path.GetFullPath(envPath);

            var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            var searched = new List<string>();
            foreach (var dir in new[] { assemblyDir, AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                if (string.IsNullOrEmpty(dir))
                    continue;
                var candidate = Path.Combine(dir, fileName);
                if (File.Exists(candidate))
                    return Path.GetFullPath(candidate);
                searched.Add(candidate);
            }

            if (required)
                throw new FileNotFoundException(
                    $"Required data file '{fileName}' was not found next to the BabyPenguin executable; " +
                    $"searched:\n  {string.Join("\n  ", searched)}\n(or point {envVariable} at the file).");
            return Path.GetFullPath(fileName);
        }

        public SemanticModel(bool addBuiltin = true, ErrorReporter? reporter = null)
        {
            Reporter = reporter ?? new ErrorReporter();
            BasicTypeNodes = new BasicTypeNodes(this);

            if (addBuiltin)
            {
                var builtinFile = ResolveDataFile("PENGUINLANG_BUILTIN", "Builtin.penguin", required: true);
                var builtinCode = File.ReadAllText(builtinFile);
                this.AddSource(builtinCode, builtinFile);

                var utilsFile = ResolveDataFile("PENGUINLANG_UTILS", "Utils.penguin", required: false);
                if (File.Exists(utilsFile))
                {
                    var utilsCode = File.ReadAllText(utilsFile);
                    this.AddSource(utilsCode, utilsFile);
                }
            }

            int i = 1;
            Passes = [
                new SemanticScopingPass(this, i++),
                new TypeElaboratePass(this, i++),
                new SymbolElaboratePass(this, i++),
                new ConstructorPass(this, i++),
                new InterfaceImplementationPass(this, i++),
                new SyntaxRewritingPass(this, i++),
                new CodeGenerationPass(this, i++),
                new MainFunctionGenerationPass(this, i++),
                new CheckReturnValuePass(this, i++),
            ];
        }

        public T GetPass<T>() where T : ISemanticPass
        {
            return Passes.OfType<T>().First();
        }

        public void Traverse(Action<ISemanticScope> action)
        {
            foreach (var ns in Namespaces)
                (ns as ISemanticScope).Traverse(action);
        }

        public IEnumerable<ISemanticScope> FindAll(Predicate<ISemanticScope> predicate)
        {
            return Namespaces.SelectMany(ns => (ns as ISemanticScope).FindChildrenIncludingSelf(predicate));
        }

        /// <summary>
        /// FindAll plus the vtable functions of the basic (primitive) types.
        /// BasicTypeNodes live outside the namespace tree (05_InterfaceImplementation
        /// concats them for the same reason), so primitive interface impls
        /// (e.g. `impl IStringOps for string` with method bodies) attach their
        /// vtables there — global passes and IR generation must see those
        /// functions or calls to them find no code container at runtime.
        /// </summary>
        public IEnumerable<ISemanticScope> FindAllIncludingBasicTypeVTables(Predicate<ISemanticScope> predicate)
        {
            foreach (var s in FindAll(predicate))
                yield return s;
            foreach (var basicType in BasicTypeNodes.Nodes.Values)
                foreach (var vtable in basicType.VTables)
                    foreach (var function in vtable.Functions)
                        if (predicate(function))
                            yield return function;
        }

        public void AddNamespace(Namespace ns)
        {
            if (Namespaces.Find(n => n.Name == ns.Name) is MergedNamespace existing)
            {
                existing.Namespaces.Add(ns);
                ns.Parent = existing;
            }
            else
            {
                var merged = new MergedNamespace(this, ns.Name);
                merged.Namespaces.Add(ns);
                Namespaces.Add(merged);
                ns.Parent = merged;
            }
        }

        public ISemanticScope? GetScopeFromSourceLocation(SourceLocation location)
        {
            ISemanticScope? result = null;

            void FindSmallestScope(ISemanticScope scope)
            {
                if (scope.SourceLocation.Contains(location))
                {
                    result = scope;
                    foreach (var child in scope.Children)
                    {
                        FindSmallestScope(child);
                    }
                }
            }

            foreach (var ns in AllNamespaces)
            {
                FindSmallestScope(ns);
            }

            return result;
        }

        // === Resolution cache (read-only mode) ===
        // After compilation completes the semantic model is immutable, so a name
        // always resolves to the same symbol/type. The VM performs millions of
        // full-name lookups (ResolveSymbol/ResolveTypeNode with default args)
        // during interpretation; without a cache each one re-scans scope children
        // linearly (profiled at ~76% of bootstrap runtime). These dictionaries
        // memoize that common case. They are populated only while the cache is
        // enabled (EnableResolutionCache), which the VM turns on once the model
        // is frozen — compilation passes, which mutate the model, never hit it.
        private Dictionary<string, ISymbol?>? _resolveSymbolCache;
        private Dictionary<string, ITypeNode?>? _resolveTypeNodeCache;

        /// <summary>
        /// Turn on read-only resolution memoization. Call only after the model is
        /// fully compiled (e.g. when the VM starts running). Compilation passes
        /// must NOT enable it — they mutate the model and would observe stale
        /// cached results. Safe to call once per model; idempotent.
        /// </summary>
        public void EnableResolutionCache()
        {
            if (_resolveSymbolCache == null)
            {
                _resolveSymbolCache = new Dictionary<string, ISymbol?>();
                _resolveTypeNodeCache = new Dictionary<string, ITypeNode?>();
            }
        }

        public ISymbol? ResolveSymbol(string name, Predicate<ISymbol>? predicate = null, ISemanticScope? scope = null, bool isOriginName = true, bool checkImportedNamespaces = true, bool requireSymbolTypeInferred = true)
        {
            // Memoize the VM's common case: full-name lookup with all defaults.
            if (_resolveSymbolCache != null && predicate == null && scope == null && isOriginName && checkImportedNamespaces && requireSymbolTypeInferred)
            {
                if (_resolveSymbolCache.TryGetValue(name, out var cached))
                    return cached;
                var result = ResolveSymbolUncached(name, predicate, scope, isOriginName, checkImportedNamespaces, requireSymbolTypeInferred);
                _resolveSymbolCache[name] = result;
                return result;
            }
            return ResolveSymbolUncached(name, predicate, scope, isOriginName, checkImportedNamespaces, requireSymbolTypeInferred);
        }

        private ISymbol? ResolveSymbolUncached(string name, Predicate<ISymbol>? predicate, ISemanticScope? scope, bool isOriginName, bool checkImportedNamespaces, bool requireSymbolTypeInferred)
        {
            var predicate_ = predicate ?? (s => true);
            var nameComponents = NameComponents.ParseName(name);
            if (nameComponents.Prefix.Count == 0)
                return ResolveShortSymbol(name, predicate, scope, isOriginName, checkImportedNamespaces, requireSymbolTypeInferred: requireSymbolTypeInferred);

            var type = ResolveTypeNode(nameComponents.PrefixString, scope: scope);
            if (type as ISemanticScope != null)
                return ResolveShortSymbol(nameComponents.Name, predicate, type as ISemanticScope, isOriginName, checkImportedNamespaces, nameComponents.IsMutable, requireSymbolTypeInferred);

            var ns = Namespaces.FirstOrDefault(n => n.Name == nameComponents.PrefixString);
            if (ns != null)
                return ResolveShortSymbol(nameComponents.Name, predicate, ns, isOriginName, checkImportedNamespaces, requireSymbolTypeInferred: requireSymbolTypeInferred);

            var prefixSymbol = ResolveSymbolUncached(nameComponents.PrefixString, predicate, scope, isOriginName, checkImportedNamespaces, requireSymbolTypeInferred: requireSymbolTypeInferred);
            if (prefixSymbol != null)
            {
                if (prefixSymbol.WithoutMutability() is FunctionSymbol functionSymbol)
                {
                    var symbol = ResolveShortSymbol(nameComponents.Name, predicate, functionSymbol.CodeContainer, isOriginName, checkImportedNamespaces, requireSymbolTypeInferred: requireSymbolTypeInferred);
                    if (symbol != null) return symbol;
                }
                else if (prefixSymbol.WithoutMutability() is VariableSymbol variableSymbol)
                {
                    var parentType = variableSymbol.TypeInfo.TypeNode as ISymbolContainer ??
                        throw new BabyPenguinException($"${nameComponents.PrefixString} is expected to be a Type", null, code: ErrorCode.E_RESOLVE_TYPE);
                    // Instance member access (`obj.member`): the member must
                    // live on the variable's OWN type — do not walk the scope
                    // chain out of the class, or a namespace-level name could
                    // hijack the lookup (e.g. `e.x` grabbing a hoisted
                    // top-level `x` when the class member is filtered out).
                    var member = parentType.Symbols
                        .FirstOrDefault(s => (isOriginName ? s.OriginName : s.Name) == nameComponents.Name && predicate_(s));
                    if (member?.IsMutable == Mutability.Auto)
                        member = new MutableSymbolProxy(member, prefixSymbol.IsMutable);
                    if (member != null)
                        return member;
                }
            }
            return null;
        }

        public ISymbol? ResolveShortSymbol(string name, Predicate<ISymbol>? predicate = null, ISemanticScope? scope = null, bool isOriginName = true, bool checkImportedNamespaces = true, Mutability parentMutability = Mutability.Immutable, bool requireSymbolTypeInferred = true, uint expressionScopeId = 0, IReadOnlyCollection<ISymbol>? excludeSymbols = null, SourceLocation? referenceLocation = null)
        {
            ISymbol? symbol = null;
            var predicate_ = predicate ?? (s => true);

            // Name-resolution exclusion window: symbols listed here are invisible
            // to THIS resolution (used while compiling a `let` initializer, where
            // the variable being declared is not in scope until the declaration
            // completes — EmperorPenguin's binding order; a shadowed outer
            // function of the same name must win inside the initializer).
            bool excluded(ISymbol s) => excludeSymbols != null && excludeSymbols.Contains(s.WithoutMutability());

            if (scope == null)
            {
                symbol = Symbols.FirstOrDefault(s => s.FullName() == name && predicate_(s) && !excluded(s));
            }
            else
            {
                if (scope is MergedNamespace mergedNamespace)
                {
                    symbol = mergedNamespace.Symbols
                        .Where(s => (isOriginName ? s.OriginName : s.Name) == name && predicate_(s) && !excluded(s))
                        .FirstOrDefault(s => !IsDeclaredAfterReference(s, referenceLocation));
                }
                else if (scope is ISymbolContainer symbolContainer)
                {
                    // When resolving by OriginName, multiple symbols from different scopes
                    // may match. Use ScopeId parent chain to find the closest visible symbol.
                    var candidates = symbolContainer.Symbols
                        .Where(s => (isOriginName ? s.OriginName : s.Name) == name && predicate_(s) && !excluded(s))
                        // Declaration order: a local is not in scope before its own
                        // declaration point. Skipping the later-declared candidates
                        // lets the lookup fall through to an outer local or a
                        // same-named free function, matching EmperorPenguin's
                        // sequential binding order (see
                        // Tests/BasicTest/CallBeforeLaterSameNamedLocal.md).
                        .Where(s => !IsDeclaredAfterReference(s, referenceLocation))
                        .ToList();

                    symbol = FindClosestVisibleSymbol(candidates, expressionScopeId, referenceLocation);
                }

                if (symbol == null && scope?.Parent != null)
                {
                    symbol = ResolveShortSymbol(name, predicate, scope.Parent, isOriginName, checkImportedNamespaces: checkImportedNamespaces, parentMutability: parentMutability, requireSymbolTypeInferred: requireSymbolTypeInferred, expressionScopeId: expressionScopeId, excludeSymbols: excludeSymbols, referenceLocation: referenceLocation);
                }

                if (symbol == null && checkImportedNamespaces)
                {
                    foreach (var ns in scope!.GetImportedNamespaces())
                    {
                        symbol = ResolveShortSymbol(name, predicate, ns, isOriginName, false, parentMutability: parentMutability, requireSymbolTypeInferred: requireSymbolTypeInferred, expressionScopeId: expressionScopeId, excludeSymbols: excludeSymbols, referenceLocation: referenceLocation);
                        if (symbol != null) break;
                    }
                }
            }

            if (symbol?.IsMutable == Mutability.Auto)
            {
                symbol = new MutableSymbolProxy(symbol, parentMutability);
            }

            if (symbol?.WithoutMutability() is VariableSymbol variableSymbol)
            {
                if (variableSymbol.TypeInferStatus != TypeInferStatus.ExplicitTyped && requireSymbolTypeInferred)
                {
                    throw new BabyPenguinException($"Variable '{variableSymbol.Name}' type was not inferred", variableSymbol.SourceLocation, code: ErrorCode.E_TYPE_INFERENCE);
                }
            }
            return symbol;
        }

        /// <summary>
        /// Whether a candidate local variable is declared strictly AFTER the
        /// reference point in the same source file — such a local is not in
        /// scope at the reference (its declaration has not completed yet) and
        /// must not shadow an outer symbol. Only locals participate: class
        /// members, parameters and globals (DeclaringScopeId == 0) keep their
        /// whole-container visibility, and locations from different files (or
        /// missing on either side) are never compared.
        /// </summary>
        private static bool IsDeclaredAfterReference(ISymbol candidate, SourceLocation? referenceLocation)
        {
            if (referenceLocation == null) return false;
            if (candidate is not VariableSymbol varSymbol) return false;
            if (varSymbol.IsTemp || varSymbol.DeclaringScopeId == 0) return false;
            var declLocation = varSymbol.SourceLocation;
            if (declLocation == null) return false;
            if (!string.Equals(declLocation.FileName, referenceLocation.FileName, StringComparison.Ordinal)) return false;
            return declLocation.RowStart > referenceLocation.RowStart
                || (declLocation.RowStart == referenceLocation.RowStart && declLocation.ColStart > referenceLocation.ColStart);
        }

        /// <summary>
        /// Compares two candidate symbols' declaration positions (later &gt; earlier).
        /// Symbols from different files or without location info compare equal.
        /// </summary>
        private static int CompareDeclarationPosition(ISymbol left, ISymbol right)
        {
            var l = left.SourceLocation;
            var r = right.SourceLocation;
            if (l == null || r == null) return 0;
            if (!string.Equals(l.FileName, r.FileName, StringComparison.Ordinal)) return 0;
            var row = l.RowStart.CompareTo(r.RowStart);
            return row != 0 ? row : l.ColStart.CompareTo(r.ColStart);
        }

        /// <summary>
        /// Finds the closest visible symbol from a list of candidates by walking up the
        /// scope parent chain from the expression's scope. This handles both visibility
        /// (excluding symbols from sibling/unrelated scopes) and shadowing (preferring
        /// symbols from closer ancestor scopes).
        /// </summary>
        private static ISymbol? FindClosestVisibleSymbol(List<ISymbol> candidates, uint expressionScopeId, SourceLocation? referenceLocation = null)
        {
            if (candidates.Count == 0) return null;
            if (candidates.Count == 1) return candidates[0];

            // If we have expression scope info, walk the parent chain to find the closest match.
            if (expressionScopeId != 0)
            {
                // Non-variable symbols (class members, functions, etc.) are always visible.
                // Prefer them only if no scoped variable is closer.
                ISymbol? nonVariableMatch = null;

                uint currentId = expressionScopeId;
                while (currentId != 0)
                {
                    ISymbol? scopedVariableMatch = null;
                    foreach (var candidate in candidates)
                    {
                        if (candidate is VariableSymbol varSymbol && varSymbol.DeclaringScopeId == currentId)
                        {
                            // Sequential shadowing inside one scope: of two
                            // same-named locals the LATER declaration wins at a
                            // reference point that follows both (the same
                            // OriginName keeps both as candidates — the second
                            // is stored under a `_N` Name). Without a reference
                            // location keep the historical first-match order.
                            if (scopedVariableMatch == null)
                                scopedVariableMatch = candidate;
                            else if (referenceLocation != null
                                && CompareDeclarationPosition(candidate, scopedVariableMatch) > 0)
                                scopedVariableMatch = candidate;
                        }
                        if (nonVariableMatch == null && candidate is not VariableSymbol)
                            nonVariableMatch = candidate;
                    }
                    if (scopedVariableMatch != null)
                        return scopedVariableMatch; // Found the closest scoped variable

                    if (!SyntaxWalker.ScopeParentMap.TryGetValue(currentId, out var parentId))
                        break;

                    currentId = parentId;
                }

                // Return variables with DeclaringScopeId == 0 (class members, params)
                // or non-variable symbols
                foreach (var candidate in candidates)
                {
                    if (candidate is VariableSymbol v && v.DeclaringScopeId == 0)
                        return candidate;
                }

                return nonVariableMatch ?? candidates.FirstOrDefault();
            }

            // No expression scope info - fall back to first match
            return candidates.FirstOrDefault();
        }

        /// <summary>
        /// Determines if a symbol is visible from a given scope ID.
        /// Walks up the scope chain to verify the symbol's declaring scope is an ancestor.
        /// </summary>
        private static bool IsSymbolVisibleFrom(ISymbol symbol, uint expressionScopeId)
        {
            if (symbol is not VariableSymbol varSymbol)
                return true; // Non-variable symbols don't have DeclaringScopeId

            if (varSymbol.DeclaringScopeId == 0)
                return true; // Symbols without scope ID info (e.g., class members, params) are always visible

            if (expressionScopeId == 0)
                return true; // If we don't have expression scope info, fall back

            // Walk up the scope chain from the expression's scope to check if the
            // symbol's declaring scope is an ancestor.
            uint currentId = expressionScopeId;
            while (currentId != 0)
            {
                if (currentId == varSymbol.DeclaringScopeId)
                    return true; // Found the declaring scope in the ancestor chain

                if (!SyntaxWalker.ScopeParentMap.TryGetValue(currentId, out var parentId))
                    break; // No parent info, stop walking

                currentId = parentId;
            }

            // The declaring scope was not found in the ancestor chain.
            // It might be in a sibling scope or an unrelated scope.
            return false;
        }

        public ITypeNode? ResolveTypeNode(string name, Predicate<ITypeNode>? predicate = null, ISemanticScope? scope = null)
        {
            // Memoize the VM's common case: full-name lookup with default args.
            if (_resolveTypeNodeCache != null && predicate == null && scope == null)
            {
                if (_resolveTypeNodeCache.TryGetValue(name, out var cached))
                    return cached;
                var result = ResolveTypeNodeUncached(name, predicate, scope);
                _resolveTypeNodeCache[name] = result;
                return result;
            }
            return ResolveTypeNodeUncached(name, predicate, scope);
        }

        private ITypeNode? ResolveTypeNodeUncached(string name, Predicate<ITypeNode>? predicate, ISemanticScope? scope)
        {
            var predicate_ = predicate ?? (t => true);
            var nameComponents = NameComponents.ParseName(name);
            if (nameComponents.IsMutable != Mutability.Auto)
                throw new BabyPenguinException("ResolveTypeNode dont support mutability", null, code: ErrorCode.E_INTERNAL);

            // native array type `array<T>` (possibly nested `array<array<T>>`).
            // `array` is a reserved type-constructor name: bare use is a clear
            // error. ELEMENT mutability is part of the array type (F3-A):
            // `array<mut T>` is a mutable element read view and a DIFFERENT
            // type from `array<T>`; `array<!mut T>` is the explicit spelling
            // of the default immutable element view (same type as a bare
            // `array<T>`). The mutability prefix on `array<...>` itself still
            // applies to the array REFERENCE (container view), resolved by
            // ResolveType above this layer.
            if (name == "array")
                throw new BabyPenguinException("array<T> requires an element type argument", null, code: ErrorCode.E_RESOLVE_TYPE);
            if (name.StartsWith("array<") && name.EndsWith(">"))
            {
                var elemText = name["array<".Length..^1].Trim();
                var elemMutability = Mutability.Auto;
                if (elemText.StartsWith("mut "))
                {
                    elemMutability = Mutability.Mutable;
                    elemText = elemText["mut ".Length..].Trim();
                }
                else if (elemText.StartsWith("!mut "))
                {
                    elemMutability = Mutability.Immutable;
                    elemText = elemText["!mut ".Length..].Trim();
                }
                // Resolve the element as an IType (not only a node) so a
                // generic-parameter substitution keeps its mutability: inside
                // a specialized body, `array<T>` with T = `mut RFoo` is the
                // same type as the written `array<mut RFoo>`.
                var elemType = ResolveType(elemText, t => predicate_(t.TypeNode!), scope);
                if (elemType?.TypeNode == null) return null;
                if (elemMutability == Mutability.Auto && elemType.IsMutable == Mutability.Mutable)
                    elemMutability = Mutability.Mutable;
                var arrayNode = GetArrayTypeNode(elemType.TypeNode, elemMutability);
                return predicate_(arrayNode) ? arrayNode : null;
            }

            // check if is a built-in type
            if (BasicTypeNodes.Nodes.TryGetValue(name, out BasicTypeNode? value))
                return value;

            // check if is 'Self'
            if (name == "Self")
            {
                if (scope is null)
                    throw new BabyPenguinException("Self is not allowed here.", SourceLocation.Empty(), code: ErrorCode.E_RESOLVE_SYMBOL);
                if (scope is ITypeNode typ)
                    return typ;
                else
                    return ResolveTypeNodeUncached(name, predicate, scope.Parent);
            }

            // check if is a function type
            if (nameComponents.NameWithPrefix == "fun" || nameComponents.NameWithPrefix == "async_fun")
            {
                var genericArgumentsFromName = nameComponents.Generics.Select(g => ResolveType(g, scope: scope)).ToList();
                if (genericArgumentsFromName.Any(a => a == null))
                    return null;
                var funType = nameComponents.NameWithPrefix == "async_fun" ? BasicTypeNodes.AsyncFun : BasicTypeNodes.Fun;
                return funType.Specialize(genericArgumentsFromName!);
            }

            // check if is a generic definition
            if (scope != null && nameComponents.Prefix.Count == 0 && nameComponents.Generics.Count == 0)
            {
                var genericAncestor = scope.FindAncestorIncludingSelf(s => s is ITypeNode genericable && genericable.IsGeneric &&
                    genericable.IsSpecialized && genericable.GenericDefinitions.Contains(name)) as ITypeNode;
                if (genericAncestor != null)
                {
                    var genericArgument = genericAncestor.GenericArguments[genericAncestor.GenericDefinitions.IndexOf(name)];
                    var res = genericArgument.TypeNode;
                    if (res == null) return null;
                    else if (predicate_(res))
                        return res;
                }
            }

            // check local type symbol
            if (scope is ISymbolContainer symbolContainer)
            {
                if (symbolContainer.Symbols.FirstOrDefault(s => s is TypeReferenceSymbol t && t.Name == name
                    && t.TypeReference.TypeNode != null && predicate_(t.TypeReference.TypeNode)) is TypeReferenceSymbol typeRefSymbol)
                {
                    return typeRefSymbol.TypeReference.TypeNode;
                }
            }

            // check avaiable namespaces
            var namespace_ = Namespaces.FirstOrDefault(ns => ns.Name == nameComponents.PrefixString);
            if (namespace_ == null && scope == null) return null;
            var namespaceCandidates = namespace_ != null ? [namespace_] : scope!.GetImportedNamespaces().ToArray();

            // determine type without generic arguments
            ITypeNode? typeCandidate = null;
            foreach (var ns in namespaceCandidates)
            {
                if (ns.Classes.FirstOrDefault(c => c.Name == nameComponents.Name && predicate_(c)) is ITypeNode cls)
                {
                    typeCandidate = cls;
                    break;
                }
                else if (ns.Enums.FirstOrDefault(e => e.Name == nameComponents.Name && predicate_(e)) is ITypeNode enm)
                {
                    typeCandidate = enm;
                    break;
                }
                else if (ns.Interfaces.FirstOrDefault(e => e.Name == nameComponents.Name && predicate_(e)) is ITypeNode intf)
                {
                    typeCandidate = intf;
                    break;
                }
                else if (ns.Symbols.FirstOrDefault(symbol => symbol is TypeReferenceSymbol s && s.Name == nameComponents.Name
                    && s.TypeReference.TypeNode != null && predicate_(s.TypeReference.TypeNode)) is TypeReferenceSymbol typeRefSymbol)
                {
                    typeCandidate = typeRefSymbol.TypeReference.TypeNode;
                    break;
                }
            }

            if (typeCandidate is null)
            {
                // Reporter.Write(DiagnosticLevel.Warning, $"Cant resolve type {nameComponents.NameWithPrefix}");
                return null;
            }

            // specialize type with generic arguments if necessary
            if (typeCandidate.IsGeneric && nameComponents.Generics.Count > 0)
            {
                if (nameComponents.Generics.All(i => i == "?"))
                {
                    return typeCandidate;
                }
                else
                {
                    var genericArgumentsFromName = nameComponents.Generics.Select(g => ResolveType(g, scope: scope)).ToList();
                    for (int i = 0; i < genericArgumentsFromName.Count; i++)
                    {
                        if (genericArgumentsFromName[i] == null)
                        {
                            // Reporter.Write(DiagnosticLevel.Warning, $"Cant resolve type for {nameComponents.Generics[i]}");
                            return null;
                        }
                    }
                    var genericTypeInfo = typeCandidate.GenericInstances.FirstOrDefault(i =>
                        i.GenericArguments.Select(i => i.FullName()).ToList().SequenceEqual(
                            genericArgumentsFromName.Select(j => j!.FullName()).ToList()));

                    genericTypeInfo ??= typeCandidate.Specialize(genericArgumentsFromName.Select(i => i!).ToList());

                    return genericTypeInfo;
                }
            }
            else if (typeCandidate.IsGeneric && nameComponents.Generics.Count == 0)
            {
                throw new BabyPenguinException($"Resolving generic type '{name}' without generic arguments is not supported. If non-specialized type is needed, use '?' as generic argument.", code: ErrorCode.E_GENERIC_ARITY);
            }
            else
            {
                return typeCandidate;
            }
        }

        public IType? ResolveType(string name, Predicate<IType>? predicate = null, ISemanticScope? scope = null, bool useImmutableAsDefault = true)
        {
            var predicate_ = predicate ?? (t => true);
            var nameComponents = NameComponents.ParseName(name);
            var nameWithoutMut = nameComponents.ToStringWithoutMutability();
            var isMutable = nameComponents.IsMutable;
            if (useImmutableAsDefault && isMutable == Mutability.Auto)
                isMutable = Mutability.Immutable;

            var typeNode = ResolveTypeNode(nameWithoutMut, t => predicate_(t.ToType(isMutable)), scope);
            if (typeNode == null)
                return null;

            // double check the generic type for correct mutability
            if (scope != null && nameComponents.Prefix.Count == 0 && nameComponents.Generics.Count == 0)
            {
                var genericAncestor = scope.FindAncestorIncludingSelf(s => s is ITypeNode genericable && genericable.IsGeneric &&
                    genericable.IsSpecialized && genericable.GenericDefinitions.Contains(name)) as ITypeNode;
                if (genericAncestor != null)
                {
                    var genericArgument = genericAncestor.GenericArguments[genericAncestor.GenericDefinitions.IndexOf(name)];
                    if (!useImmutableAsDefault && isMutable != Mutability.Auto)
                        throw new BabyPenguinException($"Setting mutability of generic argument is not allowed", null, code: ErrorCode.E_INTERNAL);
                    else
                        isMutable = genericArgument.IsMutable;
                }
            }

            // Native arrays follow the same immutable-by-default rule as
            // every other type: a bare `array<T>` (Auto) folds to Immutable
            // (above and in ArrayTypeNode.ToType). Read magic methods
            // (at/size/iter) take immutable receivers; write paths
            // (set/iter_mut/fill) require an explicit `mut array<T>`.
            // ELEMENT mutability (`array<mut T>`) is orthogonal and lives on
            // the ArrayTypeNode; it does not change the container view.

            return typeNode.ToType(isMutable);
        }

        public int CurrentPassIndex { get; set; } = 0;

        public void CatchUp(ISemanticNode node)
        {
            for (int i = 0; i <= Math.Min(CurrentPassIndex, Passes.Count - 1); i++)
            {
                var pass = Passes[i];
                if (node is ISemanticScope scp)
                {
                    foreach (var child in scp.FindChildrenIncludingSelf(s => true).ToList())
                    {
                        pass.Process(child);
                    }
                }
                else
                {
                    pass.Process(node);
                }
            }
        }

        public void Compile()
        {
            // Static port/driver registries are per-compilation state (ports
            // register under randomly-suffixed file namespaces, so stale
            // entries from a previous in-process compilation can only cause
            // false topology errors and leaks).
            PortRegistry.Reset();

            for (CurrentPassIndex = 0; CurrentPassIndex < Passes.Count; CurrentPassIndex++)
            {
                var pass = Passes[CurrentPassIndex];
                pass.Process();

                var report = pass.Report;
                if (!string.IsNullOrEmpty(report))
                    Reporter.Write(DiagnosticLevel.Debug, $"Pass {pass.GetType().Name} report:\n" + report);
                Reporter.Write(DiagnosticLevel.Info, $"Pass {pass.GetType().Name} completed");
            }

            // Static connect-topology checks (multi-driver inputs, unconnected
            // inputs, output driver uniqueness) — after every construct body
            // has been bound.
            PortTopologyValidator.Validate(this);
        }

        public List<string> Files { get; } = [];

        /// <summary>
        /// CLI --define K=V pre-seed layer for the file-scoped conditional
        /// compilation store (batch 2.2): cloned into every file's define
        /// store before splicing, so all files see the CLI defines while code
        /// #defines stay file-local. Set before <see cref="Compile"/> runs.
        /// </summary>
        public IReadOnlyDictionary<string, string> CliDefines { get; set; } = new Dictionary<string, string>();

        public void AddSource(string? source, string fileName)
        {
            var context = PenguinParser.Parse(source ?? File.ReadAllText(fileName), fileName, Reporter);
            // File-scoped meta splice (#define/#if/#elif/#else/#while) runs on
            // the parse contexts before the syntax tree is built — downstream
            // passes only ever see the unrolled, meta-free tree.
            MetaSplicer.Rewrite(context, fileName, Reporter, CliDefines);
            var syntaxCompiler = new SyntaxCompiler(fileName, context, Reporter);

            syntaxCompiler.Compile();

            foreach (var ns in syntaxCompiler.Namespaces)
            {
                AddNamespace(new Namespace(this, ns));
            }
            Files.Add(fileName);
        }

        public void WriteReport(string file)
        {
            if (File.Exists(file))
                File.Delete(file);
            using (var f = File.OpenWrite(file))
            using (var sb = new StreamWriter(f))
            {
                sb.WriteLine($"BabyPenguin Compile report for: ");
                foreach (var s in Files.Select(i => Path.GetFullPath(i)))
                    sb.WriteLine($"    {s}");
                sb.WriteLine("");

                sb.WriteLine("=======================================================");
                sb.WriteLine($"AST:");
                sb.WriteLine("=======================================================");
                sb.WriteLine(string.Join("\n", Namespaces.SelectMany(x => x.Namespaces).SelectMany(ns => ns.SyntaxNode?.PrettyPrint(0, "Namespace") ?? [])));

                sb.WriteLine("=======================================================");
                sb.WriteLine($"Symbols:");
                sb.WriteLine("=======================================================");

                foreach (var obj in FindAll(o => o is ISymbolContainer).Cast<ISymbolContainer>())
                {
                    sb.WriteLine("----------------------------------------------");
                    sb.WriteLine($"{obj.FullName()}");
                    sb.WriteLine("----------------------------------------------");
                    sb.WriteLine(obj.PrintSymbolTable());
                    sb.WriteLine();

                    if (obj is ITypeNode typeNode)
                    {
                        foreach (var inst in typeNode.GenericInstances.Cast<ISymbolContainer>())
                        {
                            sb.WriteLine("----------------------------------------------");
                            sb.WriteLine($"{obj.FullName()}");
                            sb.WriteLine("----------------------------------------------");
                            sb.WriteLine(obj.PrintSymbolTable());
                            sb.WriteLine();
                        }
                    }
                }

                sb.WriteLine("=======================================================");
                sb.WriteLine($"Compiled IL:");
                sb.WriteLine("=======================================================");

                foreach (var obj in FindAll(o => o is ICodeContainer))
                {
                    sb.WriteLine("----------------------------------------------");
                    sb.WriteLine($"{obj.FullName()}");
                    sb.WriteLine("----------------------------------------------");
                    if (obj.SyntaxNode == null)
                        sb.WriteLine("No AST available.");
                    else
                        sb.WriteLine(Tools.FormatPenguinLangSource(obj.SyntaxNode.BuildText()));
                    if (obj is ICodeContainer codeContainer && codeContainer.Instructions.Count > 0)
                    {
                        sb.WriteLine("----------------------------------------------");
                        sb.WriteLine(codeContainer.PrintInstructionsTable());
                        sb.WriteLine();
                    }
                }
            }
        }

        public Or<ISymbol, IType>? GetDefinitionFromSourceLocation(SourceLocation sourceLocation)
        {
            var scope = GetScopeFromSourceLocation(sourceLocation);
            if (scope?.SyntaxNode == null) return null;

            Or<ISymbol, IType>? result = null;

            scope.SyntaxNode.TraverseChildren((node, parent) =>
            {
                if (node.SourceLocation.Contains(sourceLocation))
                {
                    if (node is TypeSpecifier typeSpecifier)
                    {
                        var type = ResolveType(typeSpecifier.Name, scope: scope);
                        if (type != null)
                            result = new(type);
                    }
                    else if (node is Identifier identifier)
                    {
                        var symbol = ResolveSymbol(identifier.Name, scope: scope);
                        if (symbol != null)
                            result = new(symbol);
                    }
                    else return true;

                    return false;
                }
                return true;
            });

            return result;
        }
    }
}