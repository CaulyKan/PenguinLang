namespace BabyPenguin.Parser.SyntaxNodes
{
    /// <summary>
    /// `match (scrutinee) { pattern [if guard] => body; ... }` — an
    /// exhaustive checked dispatch expression (see
    /// .agents/plans/match-expression.md). The match introduces no IR or
    /// bound-layer node: at binding time it is rewritten in-memory into an
    /// equivalent if / try-bind / is / == chain (MatchRewriter) and fed back
    /// through the existing binder. This node only exists between parse and
    /// binding.
    /// </summary>
    public class MatchExpression : SyntaxNode, ISyntaxExpression
    {
        public override void Build(SyntaxWalker walker, ParserRuleContext ctx)
        {
            base.Build(walker, ctx);

            if (ctx is MatchExpressionContext context)
            {
                Scrutinee = Build<Expression>(walker, context.expression()).GetEffectiveExpression();
                Arms = context.matchArm().Select(a => Build<MatchArm>(walker, a)).ToList();
            }
            else throw new NotImplementedException();
        }

        public override void FromString(string source, ErrorReporter reporter)
        {
            var syntaxNode = PenguinParser.Parse(source, "annoymous", p => p.matchExpression(), reporter);
            var walker = new SyntaxWalker("annoymous", reporter);
            Build(walker, syntaxNode);
        }

        [ChildrenNode]
        public ISyntaxExpression? Scrutinee { get; set; }

        [ChildrenNode]
        public List<MatchArm> Arms { get; set; } = [];

        public ISyntaxExpression GetEffectiveExpression() => this;

        public bool IsSimple => false;

        // ── Binding-time memoization (non-serialized, absent in freshly
        // parsed trees). ResolveExpressionType and AddExpression both enter
        // through EnsureRewritten so the subtree is built exactly once.

        /// <summary>Rewrite product: the if/try-bind/is/== chain root.</summary>
        public SyntaxNode? RewrittenTree { get; set; }

        /// <summary>The temp symbol holding the once-evaluated scrutinee ("$m").</summary>
        public ISymbol? ScrutineeTempSymbol { get; set; }

        /// <summary>Synthesized `let` declarations inside the rewrite product
        /// (`mut v` payload bindings, bare-binding arms) paired with the
        /// explicit type they are registered with — they bypassed pass 03,
        /// so the rewriter registers their symbols itself right before the
        /// rewritten subtree is compiled.</summary>
        public List<(Declaration Decl, IType Type)> SynthesizedDeclarations { get; } = [];

        public override string ToShortString() => "match";

        public override string BuildText()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("match (");
            sb.Append(Scrutinee!.BuildText());
            sb.Append(") {");
            foreach (var arm in Arms)
            {
                sb.Append("\n");
                sb.Append(arm.BuildText());
            }
            sb.Append("\n}");
            return sb.ToString();
        }
    }

    /// <summary>One `pattern [if guard] => body;` arm.</summary>
    public class MatchArm : SyntaxNode
    {
        public override void Build(SyntaxWalker walker, ParserRuleContext ctx)
        {
            base.Build(walker, ctx);

            if (ctx is MatchArmContext context)
            {
                Pattern = Build<MatchPattern>(walker, context.matchPattern());
                var exprs = context.expression();
                if (exprs.Length == 2)
                {
                    Guard = Build<Expression>(walker, exprs[0]).GetEffectiveExpression();
                    Body = Build<Expression>(walker, exprs[1]).GetEffectiveExpression();
                }
                else
                {
                    Body = Build<Expression>(walker, exprs[0]).GetEffectiveExpression();
                }
            }
            else throw new NotImplementedException();
        }

        [ChildrenNode]
        public MatchPattern Pattern { get; set; } = null!;

        [ChildrenNode]
        public ISyntaxExpression? Guard { get; set; }

        [ChildrenNode]
        public ISyntaxExpression Body { get; set; } = null!;

        public override void FromString(string source, ErrorReporter reporter)
        {
            var syntaxNode = PenguinParser.Parse(source, "annoymous", p => p.matchArm(), reporter);
            var walker = new SyntaxWalker("annoymous", reporter);
            Build(walker, syntaxNode);
        }

        public override string ToShortString() => "arm";

        public override string BuildText()
        {
            var guardText = Guard != null ? $" if ({Guard.BuildText()})" : "";
            return $"{Pattern.BuildText()}{guardText} => {Body.BuildText()};";
        }
    }

    /// <summary>
    /// A match pattern. The parser records the SHAPE only; the semantic
    /// layer (MatchRewriter) decides, per scrutinee type, whether a bare
    /// name is a variant short-name (variant names take priority, Rust
    /// rule) or a value binding.
    /// </summary>
    public class MatchPattern : SyntaxNode
    {
        public enum PatternKind
        {
            /// <summary>Literal arm: integer / string / bool (text kept verbatim).</summary>
            Literal,
            /// <summary>Name-shaped: `none`, `T.v`, `some(x)`, `some(mut x)`, `some(_)`, bare `t`, `mut t`.</summary>
            Name,
            /// <summary>`a | b` — payload-less members only.</summary>
            Or,
        }

        public override void Build(SyntaxWalker walker, ParserRuleContext ctx)
        {
            base.Build(walker, ctx);

            if (ctx is MatchPatternContext context)
            {
                if (context.orPattern() != null)
                {
                    Kind = PatternKind.Or;
                    OrMembers = context.orPattern().orPatternMember()
                        .Select(m => Build<MatchPattern>(walker, m))
                        .ToList();
                }
                else if (FillFrom(context.literalPattern(), context.variantPattern()))
                {
                    // filled in place
                }
                else throw new NotImplementedException();
            }
            else if (ctx is OrPatternMemberContext member)
            {
                if (!FillFrom(member.literalPattern(), member.variantPattern()))
                    throw new NotImplementedException();
            }
            else throw new NotImplementedException();
        }

        private bool FillFrom(LiteralPatternContext? literal, VariantPatternContext? variant)
        {
            if (literal != null)
            {
                Kind = PatternKind.Literal;
                LiteralText = literal.GetText();
                return true;
            }
            if (variant != null)
            {
                Kind = PatternKind.Name;
                // 'mut' is not a dedicated accessor on this context (it
                // appears in several rules) — detect via the first token,
                // the same text convention Declaration.cs uses for
                // `let mut`.
                HasMutPrefix = variant.Start.Text == "mut";
                FirstSegment = variant.identifierWithGeneric().GetText();
                LastSegment = variant.identifier()?.GetText();
                if (variant.payloadPattern() is { } pp)
                {
                    HasPayload = true;
                    // payloadPattern starts with '(' — the mut prefix (when
                    // present) is a child token, not the Start token.
                    PayloadIsMut = pp.children.Any(c => c is Antlr4.Runtime.Tree.ITerminalNode t && t.Symbol.Text == "mut");
                    PayloadName = pp.identifier().GetText();
                }
                return true;
            }
            return false;
        }

        public override void FromString(string source, ErrorReporter reporter)
        {
            var syntaxNode = PenguinParser.Parse(source, "annoymous", p => p.matchPattern(), reporter);
            var walker = new SyntaxWalker("annoymous", reporter);
            Build(walker, syntaxNode);
        }

        public PatternKind Kind { get; set; }

        /// <summary>Literal arm text verbatim (`123`, `"abc"`, `true`). A leading `'` marks a char constant — rejected semantically (V1).</summary>
        public string? LiteralText { get; set; }

        /// <summary>`mut` prefix on a name pattern (binding only).</summary>
        public bool HasMutPrefix { get; set; }

        /// <summary>First (or only) path segment, verbatim including generic arguments (`Option<i32>`).</summary>
        public string? FirstSegment { get; set; }

        /// <summary>Second path segment after `.` (full-path form); null for short names.</summary>
        public string? LastSegment { get; set; }

        public bool HasPayload { get; set; }
        public string? PayloadName { get; set; }
        public bool PayloadIsMut { get; set; }

        public List<MatchPattern> OrMembers { get; set; } = [];

        /// <summary>The variant name this pattern refers to (short form), i.e. the last path segment — `none`, `json_null`.</summary>
        public string ShortName => LastSegment ?? FirstSegment!;

        public override string ToShortString() => Kind switch
        {
            PatternKind.Literal => LiteralText ?? "?",
            PatternKind.Name => FirstSegment ?? "?",
            PatternKind.Or => "or",
            _ => throw new NotImplementedException(),
        };

        public override string BuildText()
        {
            switch (Kind)
            {
                case PatternKind.Literal:
                    return LiteralText!;
                case PatternKind.Name:
                    {
                        var sb = new System.Text.StringBuilder();
                        if (HasMutPrefix) sb.Append("mut ");
                        sb.Append(FirstSegment);
                        if (LastSegment != null) sb.Append('.').Append(LastSegment);
                        if (HasPayload) sb.Append('(').Append(PayloadIsMut ? "mut " : "").Append(PayloadName).Append(')');
                        return sb.ToString();
                    }
                case PatternKind.Or:
                    return string.Join(" | ", OrMembers.Select(m => m.BuildText()));
                default:
                    throw new NotImplementedException();
            }
        }
    }
}
