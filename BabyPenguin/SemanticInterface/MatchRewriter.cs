using BabyPenguin.Parser;
using BabyPenguin.Parser.SyntaxNodes;
using BabyPenguin.SemanticNode;
using BabyPenguin.Type;

namespace BabyPenguin.SemanticInterface
{
    /// <summary>
    /// Binding-time rewriter for `match` expressions (design:
    /// .agents/plans/match-expression.md §6; strategy:
    /// .agents/plans/match-implementation.md §0).
    ///
    /// A match adds NO IR or bound-layer node. At binding time — after the
    /// scrutinee's type is known (needed to resolve short variant names like
    /// `none` to full paths) — the whole expression is rewritten in memory
    /// into an equivalent if / try-bind / is / == chain and fed back through
    /// the existing binder:
    ///
    ///   some(v)  => b      if (let v := $m.some) { b } else { NEXT }   (try-bind reused verbatim)
    ///   some(mut v) => b   if ($m is T.some) { let mut v = $m.some; b } else { NEXT }
    ///   some(_)  => b      if ($m is T.some) { b } else { NEXT }
    ///   none     => b      if ($m is T.none) { b } else { NEXT }
    ///   a | b    => x      if ($m is T.a || $m is T.b) { x } else { NEXT }
    ///   lit      => b      if ($m == lit) { b } else { NEXT }
    ///   t        => b      { let t = $m; b }              (always hits, closes the chain)
    ///   _        => b      { b }                           (always hits, closes the chain)
    ///   P if g => b        condition becomes `P &amp;&amp; g` — the P1 try-bind &amp;&amp; chain
    ///                       puts the arm binding in scope for g; a failing
    ///                       guard makes the whole condition false and the
    ///                       else chain falls through to the next arm.
    ///                       Wildcard/binding arms (no P) nest
    ///                       { if (g) { b } else { NEXT } } instead.
    ///
    /// `$m` is a temp symbol the scrutinee is evaluated into ONCE (BP is a
    /// register VM — the symbol IS `$m`, no synthetic local needed); every
    /// arm condition and guard reads it. Exhaustiveness / reachability are
    /// checked on the ORIGINAL arms (errors carry pattern source locations)
    /// before any subtree is built.
    ///
    /// Arm binding names must be UNIQUE within one match: symbol resolution
    /// falls back to container-wide name matching, so two arms binding the
    /// same name would let the second arm's body silently read the FIRST
    /// arm's variable. When names repeat across arms the later ones are
    /// renamed (`v__match&lt;k&gt;`) and their body/guard identifier references
    /// are rewritten with them (a shadowing declaration of the same name in
    /// the arm body is rejected — too rare to model).
    /// </summary>
    public static class MatchRewriter
    {
        // ───────────────────────── entry points ─────────────────────────

        /// <summary>
        /// Build (once, memoized on the node) the rewrite product for `m`.
        /// Both ResolveExpressionType and AddExpression go through this, so
        /// the subtree — and the `$m` temp symbol — are created exactly once.
        /// Throws BabyPenguinException on any pattern semantic error.
        /// </summary>
        public static ISyntaxExpression EnsureRewritten(MatchExpression m, ICodeContainer container)
        {
            if (m.RewrittenTree is ISyntaxExpression done) return done;

            var scrutType = container.ResolveExpressionType(m.Scrutinee!);

            var isEnum = scrutType.TypeNode is IEnumNode;
            var isPrim = scrutType.IsBoolType || scrutType.IsNumericType || scrutType.IsStringType
                || scrutType.TypeNode?.Type == TypeEnum.Char;
            if (!isEnum && !isPrim)
                throw new BabyPenguinException(
                    $"match scrutinee type '{scrutType.TypeNode?.FullName()}' is not matchable: only enum, numeric, bool, string and char scrutinees are supported (class/interface dispatch is a V2 feature)",
                    m.Scrutinee!.SourceLocation, code: ErrorCode.E_MATCH_SCRUTINEE_NOT_MATCHABLE);

            // $m — evaluated once, read by every arm/guard.
            var scrutSym = container.AllocTempSymbol(scrutType, m.Scrutinee.SourceLocation);
            m.ScrutineeTempSymbol = scrutSym;

            var arms = m.Arms.Select((a, i) => ResolveArm(a, i, scrutType, container)).ToList();

            ResolveBindingCollisions(m, arms, container);
            CheckExhaustivenessAndReachability(m, arms, scrutType);

            // Payload-binding arms ride the try-bind path; a `mut v` binding
            // stages through a scratch name (the then block re-binds
            // `let mut v = scratch`). Compute the scratch names up front —
            // the pre-registration below and BuildChain share them.
            foreach (var info in arms)
            {
                if (info.Shape != MatchArmShape.VariantPayload || info.PayloadWildcard) continue;
                if (info.BindingMut)
                {
                    info.TryBindName = UniqueScratchName(info.FinalBindingName, container);
                    if (info.Arm.Guard is SyntaxNode guardNode)
                        RenameIdentifier(guardNode, info.FinalBindingName, info.TryBindName);
                }
                else
                {
                    info.TryBindName = info.FinalBindingName;
                }
            }

            var (tree, terminalDummy) = BuildChain(m, arms, scrutSym.Name, scrutType, container);

            // Pre-register the try-bind pattern variables NOW (instead of
            // waiting for the chain's type resolution to reach each
            // TryBindExpression): a NESTED match in an arm body resolves
            // against the outer binding during ITS EnsureRewritten — which
            // the if-expression type walk reaches after the then-block, so
            // the outer Condition's registration would come too late. The
            // ResolveExpressionType TryBind case is check-then-register and
            // reuses these registrations.
            foreach (var info in arms)
            {
                if (info.TryBindName == null) continue;
                if (container.Model.ResolveShortSymbol(info.TryBindName, scope: container, requireSymbolTypeInferred: false) == null)
                    container.AddVariableSymbol(info.TryBindName, true, new Or<string, IType>(info.VariantDecl!.TypeInfo),
                        info.Arm.Pattern.SourceLocation, null, false, null, Mutability.Unspecified, m.ScopeId);
            }

            // A conditional FIRST arm leaves the terminal dummy block as the
            // chain's final else. Runtime-unreachable (exhaustiveness), but
            // codegen type-checks it against the match's target — give it a
            // trailing reference to a temp of the CHAIN's type so the check
            // passes (with a plain empty block a value-context match would
            // fail with "Cant assign void to T", the same restriction as a
            // hand-written `if (c) { v } else { }`).
            if (terminalDummy != null)
            {
                var resultType = container.ResolveExpressionType((ISyntaxExpression)tree);
                var resultTemp = container.AllocTempSymbol(resultType, m.SourceLocation);
                terminalDummy.TrailingExpression = MakeScrutRef(resultTemp.Name, m.ScopeId, m.SourceLocation);
            }

            m.RewrittenTree = tree;
            return (ISyntaxExpression)tree;
        }

        /// <summary>
        /// Register the synthesized `let` declarations of the rewrite
        /// product. They bypassed pass 03 (SymbolElaborate), so
        /// AddLocalDeclaration would not find their symbols; register them
        /// here, right before the rewritten subtree is compiled. Idempotent.
        /// </summary>
        public static void RegisterSynthesizedDeclarations(MatchExpression m, ICodeContainer container)
        {
            foreach (var (decl, type) in m.SynthesizedDeclarations)
            {
                if (container.Model.ResolveShortSymbol(decl.Name!, scope: container, requireSymbolTypeInferred: false) != null)
                    continue; // already registered (defensive; codegen runs once)
                container.AddVariableSymbol(decl.Name!, true, new Or<string, IType>(type),
                    decl.SourceLocation, null, false, decl, Mutability.Unspecified, 0);
            }
        }

        // ───────────────────────── arm resolution ─────────────────────────

        public enum MatchArmShape
        {
            VariantNoPayload,
            VariantPayload,
            Literal,
            OrVariant,
            OrLiteral,
            Wildcard,
            Binding,
        }

        public sealed class MatchArmInfo
        {
            public required MatchArm Arm { get; init; }
            public required int Index { get; init; }
            public required MatchArmShape Shape { get; init; }
            /// <summary>Resolved variant (short) name for VariantNoPayload / VariantPayload.</summary>
            public string? VariantName { get; init; }
            /// <summary>Semantic variant declaration (payload type) for variant arms.</summary>
            public SemanticNode.EnumDeclaration? VariantDecl { get; init; }
            public string? LiteralText { get; init; }
            public List<string>? OrVariantNames { get; init; }
            public List<string> OrLiteralTexts { get; init; } = [];
            /// <summary>Payload binding (some(v)) or whole-value binding (t); null for wildcard/`some(_)`.</summary>
            public string? BindingName { get; init; }
            public bool BindingMut { get; init; }
            public bool PayloadWildcard { get; init; }
            /// <summary>Binding name after cross-arm collision renaming.</summary>
            public string FinalBindingName { get; set; } = "";
            /// <summary>Name bound by the synthesized try-bind (payload arms):
            /// FinalBindingName for immutable bindings, a `__t` scratch for
            /// mut bindings (re-bound as `let mut` in the then block).</summary>
            public string? TryBindName { get; set; }

            public bool HasGuard => Arm.Guard != null;
            public bool IsAlwaysMatching => Shape is MatchArmShape.Wildcard or MatchArmShape.Binding;
        }

        /// <summary>Shape classification of a single pattern (shared by plain and or-member patterns).</summary>
        private sealed record NameShape(
            bool IsWildcard,
            bool IsVariant,
            bool VariantHasPayload,
            string? VariantName,
            SemanticNode.EnumDeclaration? VariantDecl,
            string? BindingName,
            bool BindingMut,
            bool PayloadWildcard);

        private static MatchArmInfo ResolveArm(MatchArm arm, int index, IType scrutType, ICodeContainer container)
        {
            var p = arm.Pattern;
            if (p.Kind == MatchPattern.PatternKind.Literal)
            {
                ValidateLiteralPattern(p, scrutType);
                return new MatchArmInfo { Arm = arm, Index = index, Shape = MatchArmShape.Literal, LiteralText = p.LiteralText };
            }
            if (p.Kind == MatchPattern.PatternKind.Or)
                return ResolveOrArm(arm, index, scrutType, container);

            var shape = ResolveNameShape(p, scrutType, container);
            MatchArmShape armShape = shape switch
            {
                { IsWildcard: true } => MatchArmShape.Wildcard,
                { IsVariant: true, VariantHasPayload: false } => MatchArmShape.VariantNoPayload,
                { IsVariant: true } => MatchArmShape.VariantPayload,
                _ => MatchArmShape.Binding,
            };
            return new MatchArmInfo
            {
                Arm = arm, Index = index, Shape = armShape,
                VariantName = shape.VariantName, VariantDecl = shape.VariantDecl,
                BindingName = shape.BindingName, BindingMut = shape.BindingMut,
                PayloadWildcard = shape.PayloadWildcard,
            };
        }

        private static MatchArmInfo ResolveOrArm(MatchArm arm, int index, IType scrutType, ICodeContainer container)
        {
            var variantNames = new List<string>();
            var literalTexts = new List<string>();
            foreach (var member in arm.Pattern.OrMembers)
            {
                if (member.Kind == MatchPattern.PatternKind.Literal)
                {
                    ValidateLiteralPattern(member, scrutType);
                    literalTexts.Add(member.LiteralText!);
                    continue;
                }
                if (member.Kind != MatchPattern.PatternKind.Name)
                    throw new BabyPenguinException(
                        $"or-pattern members must be payload-less variants or literals — '{member.BuildText()}'",
                        member.SourceLocation, code: ErrorCode.E_PATTERN_TYPE_MISMATCH);

                var shape = ResolveNameShape(member, scrutType, container);
                if (shape.IsVariant && !shape.VariantHasPayload)
                    variantNames.Add(shape.VariantName!);
                else
                    throw new BabyPenguinException(
                        $"or-pattern members must be payload-less variants or literals — '{member.BuildText()}' binds or carries a payload",
                        member.SourceLocation, code: ErrorCode.E_PATTERN_TYPE_MISMATCH);
            }

            if (variantNames.Count > 0 && literalTexts.Count > 0)
                throw new BabyPenguinException(
                    "or-pattern cannot mix variants and literals",
                    arm.Pattern.SourceLocation, code: ErrorCode.E_PATTERN_TYPE_MISMATCH);

            return new MatchArmInfo
            {
                Arm = arm, Index = index,
                Shape = variantNames.Count > 0 ? MatchArmShape.OrVariant : MatchArmShape.OrLiteral,
                OrVariantNames = variantNames,
                OrLiteralTexts = literalTexts,
            };
        }

        private static void ValidateLiteralPattern(MatchPattern p, IType scrutType)
        {
            var lit = p.LiteralText!;
            var loc = p.SourceLocation;

            string kind;
            if (lit == "true" || lit == "false") kind = "bool";
            else if (lit.StartsWith('"')) kind = "string";
            else if (lit.StartsWith('\''))
                throw new BabyPenguinException(
                    $"char literal patterns ('{lit}') are not supported in match V1 — use an `_ if (x == ...)` guard instead",
                    loc, code: ErrorCode.E_UNSUPPORTED);
            else kind = "numeric";

            bool ok = kind switch
            {
                "bool" => scrutType.IsBoolType,
                "string" => scrutType.IsStringType,
                _ => scrutType.IsNumericType,
            };
            if (!ok)
                throw new BabyPenguinException(
                    $"literal pattern '{lit}' ({kind}) does not match scrutinee type '{scrutType.TypeNode?.FullName()}'",
                    loc, code: ErrorCode.E_PATTERN_TYPE_MISMATCH);
        }

        private static NameShape ResolveNameShape(MatchPattern p, IType scrutType, ICodeContainer container)
        {
            var loc = p.SourceLocation;
            var enm = scrutType.TypeNode as IEnumNode;

            // `mut` is only meaningful on a bare binding.
            if (p.HasMutPrefix && (p.LastSegment != null || p.HasPayload))
                throw new BabyPenguinException(
                    $"'mut' on pattern '{p.BuildText()}' is only valid on a bare value binding (mut t), not on a variant pattern",
                    loc, code: ErrorCode.E_PATTERN_TYPE_MISMATCH);

            // `_` wildcard (bare form).
            if (p.LastSegment == null && !p.HasPayload && !p.HasMutPrefix && p.FirstSegment == "_")
                return new NameShape(true, false, false, null, null, null, false, false);
            if (p.HasMutPrefix && p.FirstSegment == "_")
                throw new BabyPenguinException(
                    "'_' cannot be a binding name (it is the wildcard pattern)",
                    loc, code: ErrorCode.E_PATTERN_TYPE_MISMATCH);

            // Payload binding validation.
            string? bindingName = null;
            var payloadWildcard = false;
            var payloadMut = false;
            if (p.HasPayload)
            {
                if (p.PayloadName == "_")
                {
                    if (p.PayloadIsMut)
                        throw new BabyPenguinException(
                            "'_' cannot be a binding name (it is the wildcard pattern)",
                            loc, code: ErrorCode.E_PATTERN_TYPE_MISMATCH);
                    payloadWildcard = true;
                }
                else
                {
                    bindingName = p.PayloadName;
                    payloadMut = p.PayloadIsMut;
                }
            }

            // Locate the variant (short name priority — Rust rule).
            SemanticNode.EnumDeclaration? variant = null;
            if (p.LastSegment != null)
            {
                // Full path `Prefix.variant`: Prefix must resolve to the scrutinee's own enum type.
                var prefixType = container.Model.ResolveTypeNode(p.FirstSegment!, scope: container);
                if (prefixType == null || prefixType.FullName() != scrutType.TypeNode!.FullName())
                    throw new BabyPenguinException(
                        $"variant pattern path '{p.BuildText()}' does not name a variant of scrutinee type '{scrutType.TypeNode.FullName()}'",
                        loc, code: ErrorCode.E_PATTERN_TYPE_MISMATCH);
                variant = enm?.EnumDeclarations.Find(d => d.Name == p.LastSegment);
                if (variant == null)
                    throw new BabyPenguinException(
                        $"'{p.LastSegment}' is not a variant of enum '{enm!.FullName()}'",
                        loc, code: ErrorCode.E_PATTERN_TYPE_MISMATCH);
            }
            else if (enm != null)
            {
                variant = enm.EnumDeclarations.Find(d => d.Name == p.FirstSegment);
            }

            if (variant != null)
            {
                var hasPayload = !variant.TypeInfo.IsVoidType;
                if (hasPayload && !p.HasPayload)
                    throw new BabyPenguinException(
                        $"variant '{variant.Name}' carries a payload — bind it: '{variant.Name}(v)' or '{variant.Name}(_)'",
                        loc, code: ErrorCode.E_PATTERN_TYPE_MISMATCH);
                if (!hasPayload && p.HasPayload)
                    throw new BabyPenguinException(
                        $"variant '{variant.Name}' has no payload, but pattern '{p.BuildText()}' binds one",
                        loc, code: ErrorCode.E_PATTERN_TYPE_MISMATCH);
                return new NameShape(false, true, hasPayload, variant.Name, variant, bindingName, payloadMut, payloadWildcard);
            }

            // Not a variant — must be a bare value binding.
            if (p.LastSegment != null || p.HasPayload)
                throw new BabyPenguinException(
                    enm == null
                        ? $"pattern '{p.BuildText()}' does not match scrutinee type '{scrutType.TypeNode?.FullName()}' (variant patterns need an enum scrutinee)"
                        : $"'{p.ShortName}' is not a variant of enum '{enm.FullName()}' and cannot bind a payload",
                    loc, code: ErrorCode.E_PATTERN_TYPE_MISMATCH);
            if (p.FirstSegment!.Contains('<'))
                throw new BabyPenguinException(
                    $"binding pattern '{p.BuildText()}' cannot carry generic arguments",
                    loc, code: ErrorCode.E_PATTERN_TYPE_MISMATCH);

            return new NameShape(false, false, false, null, null, p.FirstSegment, p.HasMutPrefix, false);
        }

        // ───────────────── binding collision → rename ─────────────────

        /// <summary>
        /// Assign each arm binding its FINAL unique name. A binding name must
        /// be unique not just within the match (symbol resolution falls back
        /// to container-wide name matching, so two arms binding the same
        /// name would cross-read) but also against symbols already in the
        /// container (locals from OUTER matches, function locals, …) — the
        /// registration paths would otherwise silently reuse/rename them and
        /// the arm body would resolve to the wrong variable. When the final
        /// name differs from the written one, body/guard identifier
        /// references are rewritten (a shadowing declaration of the same
        /// name in the arm body is rejected — too rare to model).
        /// </summary>
        private static void ResolveBindingCollisions(MatchExpression m, List<MatchArmInfo> arms, ICodeContainer container)
        {
            var taken = new HashSet<string>();
            var renamed = new List<MatchArmInfo>();
            foreach (var info in arms)
            {
                if (info.BindingName == null) continue;
                var final = UniqueBindingName(info.BindingName, info.Index, container, taken);
                taken.Add(final);
                info.FinalBindingName = final;
                if (final != info.BindingName) renamed.Add(info);
            }

            foreach (var info in renamed)
            {
                if (info.Arm.Guard is SyntaxNode guardNode)
                    RenameIdentifier(guardNode, info.BindingName!, info.FinalBindingName);
                RenameIdentifier((SyntaxNode)info.Arm.Body, info.BindingName!, info.FinalBindingName);
            }
        }

        private static string UniqueBindingName(string baseName, int index, ICodeContainer container, HashSet<string> taken)
        {
            bool exists(string name) =>
                taken.Contains(name)
                || container.Model.ResolveShortSymbol(name, scope: container, requireSymbolTypeInferred: false) != null;
            if (!exists(baseName)) return baseName;
            var candidate = $"{baseName}__match{index}";
            var n = 0;
            while (exists(candidate))
                candidate = $"{baseName}__match{index}_{n++}";
            return candidate;
        }

        /// <summary>Container-unique scratch name for a `some(mut v)` arm's
        /// try-bind staging copy (`v__t`).</summary>
        private static string UniqueScratchName(string baseName, ICodeContainer container)
        {
            var candidate = baseName + "__t";
            var n = 0;
            while (container.Model.ResolveShortSymbol(candidate, scope: container, requireSymbolTypeInferred: false) != null)
                candidate = $"{baseName}__t{n++}";
            return candidate;
        }

        /// <summary>
        /// Rename identifier references FROM → TO inside subtree, stopping at
        /// any shadowing declaration of FROM (a same-named let/for/lambda
        /// parameter in the arm body). Shadowing + cross-arm rename is a
        /// corner too rare to model — report E_UNSUPPORTED instead of
        /// silently misbinding.
        /// </summary>
        private static void RenameIdentifier(SyntaxNode root, string from, string to)
        {
            var shadowed = false;
            root.TraverseChildren((n, _) =>
            {
                if (n is Declaration d && d.Name == from) { shadowed = true; return false; }
                if (n is ForStatement f && f.Declaration?.Name == from) { shadowed = true; return false; }
                if (n is LambdaFunctionExpression lam && lam.Parameters.Any(pp => pp.Name == from)) { shadowed = true; return false; }
                return true;
            });
            if (shadowed)
                throw new BabyPenguinException(
                    $"pattern binding '{from}' is shadowed by a declaration inside the arm body — rename the binding (cross-arm '{from}' bindings cannot be auto-renamed around a shadow)",
                    root.SourceLocation, code: ErrorCode.E_UNSUPPORTED);

            root.TraverseChildren((n, _) =>
            {
                if (n is PrimaryExpression pe
                    && pe.PrimaryExpressionType == PrimaryExpression.Type.Identifier
                    && pe.Identifier!.Name == from)
                {
                    pe.Identifier.LiteralName = to;
                }
                return true;
            });
        }

        // ───────────── exhaustiveness & reachability ─────────────

        private static void CheckExhaustivenessAndReachability(MatchExpression m, List<MatchArmInfo> arms, IType scrutType)
        {
            if (scrutType.TypeNode is IEnumNode enm)
            {
                var allVariants = enm.EnumDeclarations.Select(d => d.Name).ToHashSet();
                var covered = new HashSet<string>();
                var sealedByAlwaysMatch = false;
                foreach (var info in arms)
                {
                    if (info.HasGuard) continue; // guarded arms never contribute coverage and are never unreachable

                    if (sealedByAlwaysMatch)
                        throw new BabyPenguinException(
                            $"match arm {info.Index + 1} is unreachable: a previous arm already matches every value",
                            info.Arm.Pattern.SourceLocation, code: ErrorCode.E_UNREACHABLE_MATCH_ARM);

                    var cover = CoverOf(info, allVariants);
                    if (cover.Count > 0 && cover.IsSubsetOf(covered))
                        throw new BabyPenguinException(
                            $"match arm {info.Index + 1} ('{info.Arm.Pattern.BuildText()}') is unreachable: its variants are already covered by earlier arms",
                            info.Arm.Pattern.SourceLocation, code: ErrorCode.E_UNREACHABLE_MATCH_ARM);
                    covered.UnionWith(cover);
                    if (info.IsAlwaysMatching) sealedByAlwaysMatch = true;
                }

                var missing = allVariants.Where(v => !covered.Contains(v)).ToList();
                if (missing.Count > 0)
                    throw new BabyPenguinException(
                        $"match is not exhaustive: variants '{string.Join("', '", missing)}' are not covered (add an arm or a `_` fallback)",
                        m.SourceLocation, code: ErrorCode.E_MATCH_NOT_EXHAUSTIVE);
            }
            else
            {
                // Primitive / bool / string / char scrutinee: need an unguarded `_`/binding fallback,
                // except bool which is exhaustive over true + false.
                var hasFallback = arms.Any(a => !a.HasGuard && a.IsAlwaysMatching);
                var boolExhaustive = scrutType.IsBoolType
                    && arms.Any(a => !a.HasGuard && a.LiteralText == "true")
                    && arms.Any(a => !a.HasGuard && a.LiteralText == "false");
                if (!hasFallback && !boolExhaustive)
                    throw new BabyPenguinException(
                        scrutType.IsBoolType
                            ? "match over bool is not exhaustive: cover both 'true' and 'false' or add a `_`/binding arm"
                            : $"match over '{scrutType.TypeNode?.FullName()}' is not exhaustive: add a `_` or binding arm (primitive scrutinees cannot be enumerated)",
                        m.SourceLocation, code: ErrorCode.E_MATCH_NOT_EXHAUSTIVE);

                var seenLiterals = new HashSet<string>();
                var sealedByAlwaysMatch = false;
                foreach (var info in arms)
                {
                    if (info.HasGuard) continue;
                    if (sealedByAlwaysMatch)
                        throw new BabyPenguinException(
                            $"match arm {info.Index + 1} is unreachable: a previous arm already matches every value",
                            info.Arm.Pattern.SourceLocation, code: ErrorCode.E_UNREACHABLE_MATCH_ARM);
                    if (info.IsAlwaysMatching) { sealedByAlwaysMatch = true; continue; }

                    var keys = info.Shape == MatchArmShape.Literal
                        ? [info.LiteralText!]
                        : info.OrLiteralTexts;
                    foreach (var key in keys)
                        if (!seenLiterals.Add(key))
                            throw new BabyPenguinException(
                                $"match arm {info.Index + 1} is unreachable: literal '{key}' is already covered by an earlier arm",
                                info.Arm.Pattern.SourceLocation, code: ErrorCode.E_UNREACHABLE_MATCH_ARM);
                }
            }
        }

        private static HashSet<string> CoverOf(MatchArmInfo info, HashSet<string> allVariants) => info.Shape switch
        {
            MatchArmShape.VariantNoPayload => [info.VariantName!],
            MatchArmShape.VariantPayload => [info.VariantName!],
            MatchArmShape.OrVariant => [.. info.OrVariantNames!],
            MatchArmShape.Wildcard => allVariants,
            MatchArmShape.Binding => allVariants,
            _ => [], // literals never reach here on an enum scrutinee (rejected in ResolveArm)
        };

        // ───────────────────────── chain building ─────────────────────────

        /// <summary>Returns the chain root and, when the FIRST arm is
        /// conditional, the terminal dummy else block (typed by the caller —
        /// see EnsureRewritten).</summary>
        private static (SyntaxNode Tree, CodeBlockExpression? TerminalDummy) BuildChain(MatchExpression m, List<MatchArmInfo> arms, string scrutName, IType scrutType, ICodeContainer container)
        {
            var reporter = container.Model.Reporter;
            var enumFullName = (scrutType.TypeNode as IEnumNode)?.FullName();

            // The terminal else: a plain empty block for now (typed by the
            // caller). Exhaustiveness makes it unreachable at runtime.
            var terminalDummy = new CodeBlockExpression
            {
                ScopeId = m.ScopeId,
                BlockScopeId = SyntaxWalker.MintChildScope(m.ScopeId),
                SourceLocation = m.SourceLocation,
            };
            SyntaxNode next = terminalDummy;
            var dummyReferenced = false;

            for (int k = arms.Count - 1; k >= 0; k--)
            {
                var info = arms[k];
                var armLoc = info.Arm.SourceLocation;
                var patternLoc = info.Arm.Pattern.SourceLocation;

                // 1. condition
                ISyntaxExpression? cond = null;
                switch (info.Shape)
                {
                    case MatchArmShape.VariantNoPayload:
                        cond = MakeIsCheck(scrutName, enumFullName!, info.VariantName!, reporter);
                        break;
                    case MatchArmShape.VariantPayload:
                        if (!info.PayloadWildcard)
                        {
                            // ANY payload binding (guarded or not) rides the
                            // try-bind path: the binding is established BEFORE
                            // the guard — the P1 `let v := e.some && g` chain —
                            // so guards can reference the arm's binding. With a
                            // plain is-check + `let` in the then block the
                            // guard would run BEFORE the let and read an
                            // uninitialized value.
                            //  - immutable binding: try-bind binds the final
                            //    name directly; no then-block let needed.
                            //  - mut binding: try-bind binds a SCRATCH copy
                            //    (guards see the scratch); the then block
                            //    re-binds `let mut v = scratch` so the body
                            //    gets the mutable binding.
                            cond = new TryBindExpression
                            {
                                VariableName = new SymbolIdentifier
                                {
                                    LiteralName = info.TryBindName!,
                                    ScopeId = m.ScopeId,
                                    SourceLocation = patternLoc,
                                },
                                RHS = new ReadMemberAccessExpression
                                {
                                    BaseExpression = MakeScrutRef(scrutName, m.ScopeId, patternLoc),
                                    Member = new SymbolIdentifier
                                    {
                                        LiteralName = info.VariantName!,
                                        ScopeId = m.ScopeId,
                                        SourceLocation = patternLoc,
                                    },
                                    ScopeId = m.ScopeId,
                                    SourceLocation = patternLoc,
                                },
                                ScopeId = m.ScopeId,
                                SourceLocation = patternLoc,
                            };
                        }
                        else
                        {
                            // some(_) — no binding, plain variant check.
                            cond = MakeIsCheck(scrutName, enumFullName!, info.VariantName!, reporter);
                        }
                        break;
                    case MatchArmShape.Literal:
                        cond = MakeEquals(scrutName, info.LiteralText!, reporter);
                        break;
                    case MatchArmShape.OrVariant:
                        {
                            var or = new LogicalOrExpression();
                            or.FromString(string.Join(" || ",
                                info.OrVariantNames!.Select(v => $"{scrutName} is {enumFullName}.{v}")), reporter);
                            or.ScopeId = m.ScopeId;
                            cond = or;
                        }
                        break;
                    case MatchArmShape.OrLiteral:
                        {
                            var or = new LogicalOrExpression();
                            or.FromString(string.Join(" || ",
                                info.OrLiteralTexts.Select(l => $"{scrutName} == {l}")), reporter);
                            or.ScopeId = m.ScopeId;
                            cond = or;
                        }
                        break;
                    case MatchArmShape.Wildcard:
                    case MatchArmShape.Binding:
                        cond = null; // always matches
                        break;
                }

                // 2. combine guard: `P && g`. Guarded wildcard/binding arms
                //    have no P — their guard nests as an inner if below.
                if (cond != null && info.HasGuard)
                {
                    cond = new LogicalAndExpression
                    {
                        SubExpressions = [cond, info.Arm.Guard!],
                        ScopeId = m.ScopeId,
                        SourceLocation = armLoc,
                    };
                }

                // 3. then-block items (synthesized `let` declarations)
                var blockItems = new List<CodeBlockItem>();
                if (info.Shape == MatchArmShape.Binding)
                {
                    // `t => b` / `mut t => b` → let [mut] t = $m;
                    var bindType = scrutType.WithMutability(info.BindingMut ? Mutability.Mutable : Mutability.Immutable);
                    blockItems.Add(MakeLetItem(info.BindingMut, info.FinalBindingName, scrutName, m, bindType, patternLoc, reporter));
                }
                else if (info.Shape == MatchArmShape.VariantPayload && info.BindingMut && !info.PayloadWildcard)
                {
                    // `some(mut v)`: the try-bind bound a scratch copy — re-bind
                    // `let mut v = scratch` in the then block (guards already saw
                    // the scratch through the try-bind && chain).
                    var payloadType = info.VariantDecl!.TypeInfo.WithMutability(Mutability.Mutable);
                    blockItems.Add(MakeLetItem(true, info.FinalBindingName, info.TryBindName!, m, payloadType, patternLoc, reporter));
                }

                // 4. then-block trailing expression: the arm body, or (for
                //    guarded always-matching arms) an inner guard if whose
                //    else continues the fallthrough chain.
                ISyntaxExpression trailing;
                if (cond == null && info.HasGuard)
                {
                    if (next == terminalDummy) dummyReferenced = true;
                    trailing = new IfExpression
                    {
                        Condition = info.Arm.Guard!,
                        MainBranch = MakeBodyBlock(m, info.Arm.Body),
                        ElseBranch = next as CodeBlockExpression,
                        ElseBranchExpression = next as IfExpression,
                        ScopeId = m.ScopeId,
                        SourceLocation = armLoc,
                    };
                }
                else
                {
                    trailing = info.Arm.Body;
                }

                var thenBlock = new CodeBlockExpression
                {
                    ScopeId = m.ScopeId,
                    BlockScopeId = SyntaxWalker.MintChildScope(m.ScopeId),
                    BlockItems = blockItems,
                    TrailingExpression = trailing,
                    SourceLocation = armLoc,
                };

                // 5. wrap in the arm's if (or let the always-matching block close the chain)
                if (cond != null)
                {
                    if (next == terminalDummy) dummyReferenced = true;
                    next = new IfExpression
                    {
                        Condition = cond,
                        MainBranch = thenBlock,
                        ElseBranch = next as CodeBlockExpression,
                        ElseBranchExpression = next as IfExpression,
                        ScopeId = m.ScopeId,
                        SourceLocation = armLoc,
                    };
                }
                else
                {
                    next = thenBlock;
                }
            }

            return (next, dummyReferenced ? terminalDummy : null);
        }

        private static PrimaryExpression MakeScrutRef(string scrutName, uint scopeId, SourceLocation loc) => new()
        {
            PrimaryExpressionType = PrimaryExpression.Type.Identifier,
            Identifier = new SymbolIdentifier { LiteralName = scrutName, ScopeId = scopeId, SourceLocation = loc },
            ScopeId = scopeId,
            SourceLocation = loc,
        };

        private static EqualityExpression MakeIsCheck(string scrutName, string enumFullName, string variant, ErrorReporter reporter)
        {
            var eq = new EqualityExpression();
            eq.FromString($"{scrutName} is {enumFullName}.{variant}", reporter);
            return eq;
        }

        private static EqualityExpression MakeEquals(string scrutName, string literalText, ErrorReporter reporter)
        {
            var eq = new EqualityExpression();
            eq.FromString($"{scrutName} == {literalText}", reporter);
            return eq;
        }

        /// <summary>
        /// Synthesize `let [mut] name = initializer;` as a CodeBlockItem. The
        /// declaration is recorded on the match node so its symbol can be
        /// registered right before compilation (it bypassed pass 03).
        /// </summary>
        private static CodeBlockItem MakeLetItem(bool mut, string name, string initializerText,
            MatchExpression m, IType declaredType, SourceLocation loc, ErrorReporter reporter)
        {
            var item = new CodeBlockItem();
            item.FromString($"{(mut ? "let mut " : "let ")}{name} = {initializerText};", reporter);
            item.SourceLocation = loc;
            item.Declaration!.SourceLocation = loc;
            m.SynthesizedDeclarations.Add((item.Declaration!, declaredType));
            return item;
        }

        private static CodeBlockExpression MakeBodyBlock(MatchExpression m, ISyntaxExpression body) => new()
        {
            ScopeId = m.ScopeId,
            BlockScopeId = SyntaxWalker.MintChildScope(m.ScopeId),
            TrailingExpression = body,
            SourceLocation = body.SourceLocation,
        };
    }
}
