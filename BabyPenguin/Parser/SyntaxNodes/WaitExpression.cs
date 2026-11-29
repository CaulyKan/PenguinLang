namespace BabyPenguin.Parser.SyntaxNodes
{

    public class WaitExpression : SyntaxNode, ISyntaxExpression
    {
        public override void Build(SyntaxWalker walker, ParserRuleContext ctx)
        {
            base.Build(walker, ctx);

            if (ctx is PostfixExpressionContext context)
            {
                Expression = context.expression().Length > 0 ? Build<Expression>(walker, context.expression(0)).GetEffectiveExpression() : null;
            }
            else throw new NotImplementedException();
        }

        public override void FromString(string source, ErrorReporter reporter)
        {
            var syntaxNode = PenguinParser.Parse(source, "annoymous", p => p.postfixExpression(), reporter);
            var walker = new SyntaxWalker("annoymous", reporter);
            Build(walker, syntaxNode);
        }

        [ChildrenNode]
        public ISyntaxExpression? Expression { get; set; }

        /// <summary>
        /// True when this node was synthesized by the implicit-wait rewriting:
        /// a bare call to a stateful (async) function is the documented
        /// shorthand for waiting on it, so the wait-rewrite pass must keep the
        /// pre-existing call semantics (never the timer form, never the
        /// "stateful callee must return IFuture" error — that rule applies
        /// only to a USER-written `wait f()`).
        /// </summary>
        public bool IsImplicitWait { get; set; }

        /// <summary>
        /// `wait change(x)` edge-detection sugar. The parser reads this as a
        /// call to a function named `change`; in wait position it instead means
        /// "park until the watched expression's value differs from its value
        /// at wait entry, then yield the new value" (`change` is not callable
        /// here — the classic idiom `let v = x; while (x == v) { wait x; }`).
        /// </summary>
        public bool IsChangeUnit =>
            Expression is FunctionCallExpression f
            && f.Callee?.GetEffectiveExpression() is PrimaryExpression { IsSimple: true } p
            && p.Text == "change"
            && f.ArgumentsExpression.Count == 1;

        /// <summary>The watched expression of the change form (precondition: IsChangeUnit).</summary>
        public ISyntaxExpression ChangeWatchedExpression =>
            ((FunctionCallExpression)Expression!).ArgumentsExpression[0];

        public bool IsSimple => false;

        public ISyntaxExpression GetEffectiveExpression() => this;

        public override string ToShortString() => "wait";

        public override string BuildText()
        {
            if (Expression == null)
                return "wait";
            else
                return $"wait {Expression!.BuildText()}";
        }
    }
}
