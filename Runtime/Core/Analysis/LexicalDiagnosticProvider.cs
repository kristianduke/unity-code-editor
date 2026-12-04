using System;
using System.Collections.Generic;
using System.Threading;

namespace Hitbox.Code
{
    /// <summary>
    /// One line of a document as <see cref="LexicalDiagnosticProvider"/> hands it to a subclass.
    /// </summary>
    public readonly ref struct LexicalLine
    {
        #region Fields

        /// <summary>The line's number, counted from zero.</summary>
        public readonly int Number;

        /// <summary>Offset of the line's first character in the snapshot.</summary>
        public readonly int Start;

        /// <summary>The line's characters, without its line ending.</summary>
        public readonly ReadOnlySpan<char> Text;

        /// <summary>The line's tokens, with positions counted from the start of the line.</summary>
        public readonly IReadOnlyList<Token> Tokens;

        /// <summary>The tokenizer state the line began in.</summary>
        public readonly LineState StartState;

        /// <summary>The tokenizer state the line ended in.</summary>
        public readonly LineState EndState;

        /// <summary>How many brackets were open when the line began.</summary>
        public readonly int BracketDepth;

        #endregion

        #region Constructors

        internal LexicalLine(int number, int start, ReadOnlySpan<char> text, IReadOnlyList<Token> tokens, LineState startState, LineState endState, int bracketDepth)
        {
            Number = number;
            Start = start;
            Text = text;
            Tokens = tokens;
            StartState = startState;
            EndState = endState;
            BracketDepth = bracketDepth;
        }

        #endregion
    }

    /// <summary>
    /// Finds the mistakes that show up in the tokens alone: brackets that do not pair up,
    /// string literals left open, and characters the tokenizer could make nothing of.
    /// </summary>
    /// <remarks>
    /// This needs no parser, so any language with a tokenizer can have it: add an instance in
    /// <see cref="ICodeServiceProvider.Contribute"/>. It is deliberately modest. It reports only
    /// what is certainly wrong, because a red underline that turns out to be mistaken costs more
    /// trust than a missed one.
    /// <para>
    /// A subclass adds what it knows about its own language by overriding
    /// <see cref="AnalyzeLine"/>, <see cref="DescribeUnfinished"/> and <see cref="End"/>.
    /// Create one instance per session: a pass keeps its working state in the instance.
    /// </para>
    /// <para>
    /// The work is done on a worker thread, which is safe because a tokenizer is required to be
    /// stateless and the snapshot never changes.
    /// </para>
    /// </remarks>
    public class LexicalDiagnosticProvider : IDiagnosticProvider
    {
        #region Fields

        /// <summary>The <see cref="CodeDiagnostic.Source"/> of everything reported here.</summary>
        public const string SourceName = "syntax";

        private const int CancellationStride = 256;
        private const int MaxPrefixLength = 3;
        private const int MaxOpenerLength = 3;

        private readonly ILineTokenizer _tokenizer;
        private readonly BracketPair[] _brackets;
        private readonly List<Token> _tokens = new List<Token>();
        private readonly List<OpenBracket> _open = new List<OpenBracket>();

        private TextSpan _unfinishedOpener;

        #endregion

        #region Properties

        public virtual AnalysisThread Thread => AnalysisThread.Background;

        public virtual int DebounceMs => 150;

        /// <summary>
        /// Where a pass stops reporting. A file that is wrong from top to bottom is not helped
        /// by ten thousand underlines.
        /// </summary>
        public int MaxDiagnostics { get; set; } = 200;

        #endregion

        #region Methods

        public void Analyze(DocumentSnapshot snapshot, List<CodeDiagnostic> output, CancellationToken cancellation)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (output == null) throw new ArgumentNullException(nameof(output));

            Run(snapshot, output, cancellation);

            int most = Math.Max(0, MaxDiagnostics);

            if (output.Count > most) output.RemoveRange(most, output.Count - most);
        }

        private void Run(DocumentSnapshot snapshot, List<CodeDiagnostic> output, CancellationToken cancellation)
        {
            _open.Clear();
            _unfinishedOpener = default;

            Begin(snapshot);

            LineState state = _tokenizer.InitialState;
            LineState initial = state;
            int lineCount = snapshot.LineCount;

            for (var number = 0; number < lineCount; number++)
            {
                if (number % CancellationStride == 0) cancellation.ThrowIfCancellationRequested();
                if (output.Count >= MaxDiagnostics) return;

                ReadOnlySpan<char> text = snapshot.GetLine(number);
                int start = snapshot.GetLineSpan(number).Start;
                LineState startState = state;

                _tokens.Clear();
                state = _tokenizer.TokenizeLine(text, startState, _tokens);

                var line = new LexicalLine(number, start, text, _tokens, startState, state, _open.Count);

                if (!AnalyzeLine(line, output)) continue;

                for (var i = 0; i < _tokens.Count; i++)
                {
                    Token token = _tokens[i];

                    if (token.Kind == TokenKind.Error)
                    {
                        output.Add(Error(new TextSpan(start + token.Start, token.Length), "Unexpected character '" + text.Slice(token.Start, token.Length).ToString() + "'."));
                    }
                    else if (token.Kind == TokenKind.UnterminatedString)
                    {
                        output.Add(Error(new TextSpan(start + token.Start, token.Length), "This literal is missing its closing quote."));
                    }
                    else if (token.Kind == TokenKind.Punctuation || token.Kind == TokenKind.Operator)
                    {
                        MatchBrackets(text, token, start, output);
                    }
                }

                // Remember what opened a construct that runs past the end of its line, in case
                // the document ends before it is closed. A line that lies wholly inside one
                // (a single token from its first column, or nothing at all) opened nothing.
                if (state != initial && _tokens.Count > 0)
                {
                    Token last = _tokens[_tokens.Count - 1];

                    if (startState == initial || _tokens.Count > 1 || last.Start > 0)
                    {
                        _unfinishedOpener = new TextSpan(start + last.Start, MeasureOpener(text.Slice(last.Start, last.Length)));
                    }
                }
            }

            cancellation.ThrowIfCancellationRequested();

            if (state != initial)
            {
                string message = DescribeUnfinished(state);

                if (message != null) output.Add(Error(_unfinishedOpener, message));
            }

            for (var i = 0; i < _open.Count && output.Count < MaxDiagnostics; i++)
            {
                output.Add(Error(new TextSpan(_open[i].Offset, 1), "'" + _open[i].Character + "' is never closed."));
            }

            End(snapshot, output);
        }

        /// <summary>Called before the first line of a pass. Reset any working state here.</summary>
        protected virtual void Begin(DocumentSnapshot snapshot)
        {
        }

        /// <summary>
        /// Called for each line, before the line's own tokens are checked.
        /// </summary>
        /// <param name="line">The line and its tokens.</param>
        /// <param name="output">List to add diagnostics to. Spans are offsets into the snapshot.</param>
        /// <returns>
        /// False to leave the line out of every built-in check, brackets included. That is for
        /// text the language itself would not read, such as the untaken branch of a
        /// conditional-compilation block.
        /// </returns>
        protected virtual bool AnalyzeLine(in LexicalLine line, List<CodeDiagnostic> output)
        {
            return true;
        }

        /// <summary>
        /// The message for a document that ends while the tokenizer is still inside something,
        /// such as a block comment. Return null to report nothing, which is the default because
        /// only the language knows whether its end state means "unfinished".
        /// </summary>
        protected virtual string DescribeUnfinished(LineState endState)
        {
            return null;
        }

        /// <summary>Called after the last line of a pass.</summary>
        protected virtual void End(DocumentSnapshot snapshot, List<CodeDiagnostic> output)
        {
        }

        /// <summary>An error from this provider.</summary>
        protected static CodeDiagnostic Error(TextSpan span, string message)
        {
            return new CodeDiagnostic(span, DiagnosticSeverity.Error, message, null, SourceName);
        }

        /// <summary>A warning from this provider.</summary>
        protected static CodeDiagnostic Warning(TextSpan span, string message)
        {
            return new CodeDiagnostic(span, DiagnosticSeverity.Warning, message, null, SourceName);
        }

        // How much of a token is the mark that opened it: the quotes of a string or the
        // slash and star of a comment, after any short letter prefix such as Python's r or f.
        // Underlining just that points at the cause without painting the whole line red.
        private static int MeasureOpener(ReadOnlySpan<char> token)
        {
            var prefix = 0;

            while (prefix < token.Length && prefix < MaxPrefixLength && char.IsLetter(token[prefix])) prefix++;

            if (prefix >= token.Length || char.IsLetterOrDigit(token[prefix]) || char.IsWhiteSpace(token[prefix])) prefix = 0;

            int end = prefix;

            while (end < token.Length && end - prefix < MaxOpenerLength && !char.IsLetterOrDigit(token[end]) && !char.IsWhiteSpace(token[end])) end++;

            return Math.Max(1, end);
        }

        private void MatchBrackets(ReadOnlySpan<char> text, Token token, int lineStart, List<CodeDiagnostic> output)
        {
            for (int column = token.Start; column < token.End; column++)
            {
                char c = text[column];

                for (var b = 0; b < _brackets.Length; b++)
                {
                    if (c == _brackets[b].Open)
                    {
                        _open.Add(new OpenBracket(c, _brackets[b].Close, lineStart + column));
                        break;
                    }

                    if (c != _brackets[b].Close) continue;

                    Close(c, lineStart + column, output);
                    break;
                }
            }
        }

        private void Close(char closer, int offset, List<CodeDiagnostic> output)
        {
            int match = _open.Count - 1;

            while (match >= 0 && _open[match].Closer != closer) match--;

            if (match < 0)
            {
                output.Add(Error(new TextSpan(offset, 1), "'" + closer + "' has no opening bracket to match."));
                return;
            }

            // Whatever was opened after the match and is still open has been skipped over.
            for (int i = _open.Count - 1; i > match; i--)
            {
                output.Add(Error(new TextSpan(_open[i].Offset, 1), "'" + _open[i].Character + "' is never closed."));
            }

            _open.RemoveRange(match, _open.Count - match);
        }

        #endregion

        #region Constructors

        /// <param name="tokenizer">The language's tokenizer.</param>
        /// <param name="configuration">Where the bracket pairs are taken from. Null for the
        /// usual round, square and curly.</param>
        public LexicalDiagnosticProvider(ILineTokenizer tokenizer, LanguageConfiguration configuration = null)
        {
            _tokenizer = tokenizer ?? throw new ArgumentNullException(nameof(tokenizer));

            IReadOnlyList<BracketPair> brackets = (configuration ?? new LanguageConfiguration()).Brackets;

            _brackets = new BracketPair[brackets?.Count ?? 0];

            for (var i = 0; i < _brackets.Length; i++) _brackets[i] = brackets[i];
        }

        #endregion

        #region Types

        private readonly struct OpenBracket
        {
            public readonly char Character;
            public readonly char Closer;
            public readonly int Offset;

            public OpenBracket(char character, char closer, int offset)
            {
                Character = character;
                Closer = closer;
                Offset = offset;
            }
        }

        #endregion
    }
}
