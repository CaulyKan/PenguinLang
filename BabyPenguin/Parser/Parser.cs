using Antlr4.Runtime;
using Antlr4.Runtime.Misc;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BabyPenguin.Parser
{

    public interface IPrettyPrint
    {
        static string PrintText(int indentLevel, string text) => new string(' ', indentLevel * 2) + text;

        IEnumerable<string> PrettyPrint(int indentLevel, string? prefix = null)
        {
            yield return new string(' ', indentLevel * 2) + (prefix ?? " ") + ToString();
        }
    }


    public class ErrorListener<S> : ConsoleErrorListener<S>
    {
        public bool HasError { get; private set; } = false;

        public ErrorReporter Reporter { get; }

        public string File { get; }

        public ParserRuleContext? CurrentContext { get; set; }

        public ErrorListener(ErrorReporter reporter, string file)
        {
            File = file;
            Reporter = reporter;
        }

        /// <summary>
        /// The diagnostic for the removed `wait n tick;` long form. The
        /// `wait n tick; long form was removed` substring is asserted on BOTH
        /// compilers (Tests/TimingTest/WaitTickExplicitUnit.md — EmperorPenguin's
        /// parser reports the same sentence).
        /// </summary>
        public const string WaitTickRemovedMessage =
            "wait n tick; long form was removed (concurrency redesign M0): only the short form exists - write wait n;";

        public override void SyntaxError(TextWriter output, IRecognizer recognizer, S offendingSymbol, int line,
            int col, string msg, RecognitionException e)
        {
            HasError = true;
            var loc = new SourceLocation(File, "", line, line, col, col);
            CurrentContext = (recognizer as PenguinLangParser)?.Context as ParserRuleContext;
            // `wait n tick;` (the long timer-wait form) was REMOVED in the
            // concurrency redesign (M0) — only `wait n;` exists. The grammar has
            // no arm for it on purpose (a 'tick' literal would become an
            // implicit token ahead of Identifier, i.e. a reserved word), so the
            // stray `tick` surfaces as a generic ANTLR syntax error on that
            // token. When it is the `tick` of a same-statement `wait <expr>`,
            // swap in the removal message (a real E_PARSE, not an internal
            // error); every other error is untouched.
            var code = ErrorCode.E_INTERNAL;
            if (recognizer is PenguinLangParser parser && offendingSymbol is IToken token
                && IsRemovedWaitTickForm(parser, token))
            {
                msg = WaitTickRemovedMessage;
                code = ErrorCode.E_PARSE;
            }
            Reporter.Write(DiagnosticLevel.Error, msg, loc, code);
            // base.SyntaxError(output, recognizer, offendingSymbol, line, col, msg, e);
        }

        /// <summary>
        /// True when <paramref name="offending"/> is the `tick` identifier of the
        /// removed `wait <expr> tick;` form: the offending token must be the
        /// identifier `tick`, and walking back over its statement
        /// (nesting-aware — a parenthesized/bracketed/block operand is stepped
        /// over as a unit; a statement-level `;` or an unbalanced opener ends
        /// the statement) the first statement-level token must be the `wait`
        /// keyword.
        /// </summary>
        private static bool IsRemovedWaitTickForm(PenguinLangParser parser, IToken offending)
        {
            if (offending.Type != PenguinLangLexer.Identifier || offending.Text != "tick") return false;
            var stream = parser.TokenStream;
            var depth = 0;
            for (var i = offending.TokenIndex - 1; i >= 0; i--)
            {
                var t = stream.Get(i);
                if (t.Channel != Lexer.DefaultTokenChannel) continue;
                if (t.Text == "wait" && t.Type != PenguinLangLexer.Identifier) return depth == 0;
                switch (t.Text)
                {
                    case ")":
                    case "]":
                    case "}":
                        depth++;
                        break;
                    case "(":
                    case "[":
                    case "{":
                        depth--;
                        if (depth < 0) return false;
                        break;
                    case ";":
                        if (depth == 0) return false;
                        break;
                }
            }
            return false;
        }
    }

    public class PenguinParser
    {
        public static void GetContext(string s)
        {

        }

        public static PenguinLangParser.CompilationUnitContext Parse(string source, string file, ErrorReporter? reporter_ = null)
        {
            var parser = PrepareParser(source, file, reporter_);
            var result = parser.Parser.compilationUnit();
            parser.ReportError();
            return result;
        }

        public static T Parse<T>(string source, string file, Func<PenguinLangParser, T> func, ErrorReporter? reporter_ = null)
        {
            var parser = PrepareParser(source, file, reporter_);
            var result = func(parser.Parser);
            try
            {
                parser.ReportError();
            }
            catch (PenguinLangException e)
            {
                throw new PenguinLangException(e.Message + "\n\nSource:\n" + source, e.CurrentContext, code: ErrorCode.E_PARSE);
            }
            return result;
        }

        public record ParserData(PenguinLangParser Parser, ErrorListener<int> LexerListener, ErrorListener<IToken> ParserListener)
        {
            public void ReportError()
            {
                if (ParserListener.HasError || LexerListener.HasError)
                {
                    var rule = (ParserListener.CurrentContext ?? LexerListener.CurrentContext)?.RuleIndex;

                    var err = string.Join("\n", ParserListener.Reporter.Messages.Where(i => i.Level == DiagnosticLevel.Error).Select(i => i.Message + " @ " + i.SourceLocation?.ToString()));

                    throw new PenguinLangException("Failed to parse input, messages: \n" + err, rule == null ? null : Parser.RuleNames[rule.Value], code: ErrorCode.E_PARSE);
                }
            }
        }

        public static ParserData PrepareParser(string source, string file, ErrorReporter? reporter_)
        {
            var reporter = reporter_ ?? new ErrorReporter();
            reporter.Write(DiagnosticLevel.Info, "parsing " + file);

            var str = new AntlrInputStream(source);
            var lexer = new PenguinLangLexer(str);
            var tokens = new CommonTokenStream(lexer);
            var parser = new PenguinLangParser(tokens);
            var listener_lexer = new ErrorListener<int>(reporter, file);
            var listener_parser = new ErrorListener<IToken>(reporter, file);
            lexer.RemoveErrorListeners();
            parser.RemoveErrorListeners();
            lexer.AddErrorListener(listener_lexer);
            parser.AddErrorListener(listener_parser);
            return new ParserData(parser, listener_lexer, listener_parser);
        }

        /// <summary>
        /// Parses source code and returns S-expression string representation of the AST.
        /// </summary>
        public static string ParseToSexp(string source, string file, ErrorReporter? reporter_ = null)
        {
            var reporter = reporter_ ?? new ErrorReporter();
            var compilationUnit = Parse(source, file, reporter);
            var walker = new SyntaxWalker(file, reporter);
            var namespaceDef = SyntaxNode.Build<NamespaceDefinition>(walker, compilationUnit);
            return SexpSerializer.Serialize(namespaceDef);
        }
    }
}