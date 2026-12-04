using System;
using System.Collections.Generic;

namespace Hitbox.Code
{
    /// <summary>
    /// A run of lines that can be folded away under the line it starts on.
    /// </summary>
    /// <remarks>
    /// Folded, <see cref="StartLine"/> stays on screen and the lines after it, up to and
    /// including <see cref="EndLine"/>, are hidden. Zero-based lines.
    /// </remarks>
    public readonly struct FoldingRange : IEquatable<FoldingRange>
    {
        #region Properties

        /// <summary>The line that stays visible: a function's signature, say.</summary>
        public int StartLine { get; }

        /// <summary>The last line hidden by the fold.</summary>
        public int EndLine { get; }

        #endregion

        #region Methods

        /// <summary>True when the range hides <paramref name="line"/>.</summary>
        public bool Hides(int line)
        {
            return line > StartLine && line <= EndLine;
        }

        public bool Equals(FoldingRange other)
        {
            return StartLine == other.StartLine && EndLine == other.EndLine;
        }

        public override bool Equals(object obj)
        {
            return obj is FoldingRange other && Equals(other);
        }

        public override int GetHashCode()
        {
            return (StartLine * 397) ^ EndLine;
        }

        public override string ToString()
        {
            return StartLine + "-" + EndLine;
        }

        #endregion

        #region Constructors

        public FoldingRange(int startLine, int endLine)
        {
            StartLine = startLine;
            EndLine = endLine;
        }

        #endregion
    }

    /// <summary>
    /// A language service that says which runs of lines can be folded.
    /// </summary>
    /// <remarks>
    /// Called on the main thread after the text changes, before the editor next draws, so it
    /// should be quick: one pass over the lines. A language without one gets
    /// <see cref="IndentationFoldingProvider"/>.
    /// </remarks>
    public interface IFoldingProvider
    {
        #region Methods

        /// <summary>Adds every range that can be folded to <paramref name="ranges"/>, in any order.</summary>
        /// <param name="document">The text.</param>
        /// <param name="tokens">The document's tokens, or null when the language has no tokenizer.</param>
        /// <param name="ranges">Where to put the ranges. Ranges of fewer than two lines are ignored.</param>
        void GetFoldingRanges(CodeDocument document, LineTokenStore tokens, List<FoldingRange> ranges);

        #endregion
    }

    /// <summary>
    /// Folds the lines indented further than the line before them: Python's blocks, and a fair
    /// guess for most other text.
    /// </summary>
    /// <remarks>
    /// A block runs to its last line that is not blank, so the blank lines after a function
    /// stay on screen when it is folded.
    /// </remarks>
    public sealed class IndentationFoldingProvider : IFoldingProvider
    {
        #region Fields

        private readonly int _tabSize;
        private readonly List<int> _openLines = new List<int>();
        private readonly List<int> _openIndents = new List<int>();

        #endregion

        #region Methods

        public void GetFoldingRanges(CodeDocument document, LineTokenStore tokens, List<FoldingRange> ranges)
        {
            _openLines.Clear();
            _openIndents.Clear();

            int lastText = -1;

            for (var line = 0; line < document.LineCount; line++)
            {
                int indent = MeasureIndent(document, line, _tabSize);

                if (indent < 0) continue;

                Close(indent, lastText, ranges);

                _openLines.Add(line);
                _openIndents.Add(indent);
                lastText = line;
            }

            Close(-1, lastText, ranges);
        }

        // Ends every open block whose line is indented at least as far as the line just found.
        private void Close(int indent, int lastText, List<FoldingRange> ranges)
        {
            for (int i = _openLines.Count - 1; i >= 0 && _openIndents[i] >= indent; i--)
            {
                if (lastText > _openLines[i]) ranges.Add(new FoldingRange(_openLines[i], lastText));

                _openLines.RemoveAt(i);
                _openIndents.RemoveAt(i);
            }
        }

        /// <summary>The width of a line's leading white space in columns, or -1 for a blank line.</summary>
        internal static int MeasureIndent(CodeDocument document, int line, int tabSize)
        {
            TextSpan span = document.GetLineSpan(line);
            var columns = 0;

            for (int i = span.Start; i < span.End; i++)
            {
                char c = document[i];

                if (c == ' ') columns++;
                else if (c == '\t') columns = (columns / tabSize + 1) * tabSize;
                else return columns;
            }

            return -1;
        }

        #endregion

        #region Constructors

        /// <param name="tabSize">How many columns a tab advances to.</param>
        public IndentationFoldingProvider(int tabSize = 4)
        {
            _tabSize = Math.Max(1, tabSize);
        }

        #endregion
    }

    /// <summary>
    /// Folds what lies between matching braces, and between <c>#region</c> and
    /// <c>#endregion</c>: C#, and other languages written with braces.
    /// </summary>
    /// <remarks>
    /// Braces inside strings and comments are told apart by their tokens, so this needs the
    /// language's tokenizer to mark real braces as <see cref="TokenKind.Punctuation"/>. A brace
    /// alone on its line folds under the line above it, so both brace styles fold under the
    /// declaration. The closing brace stays on screen.
    /// </remarks>
    public sealed class BracketFoldingProvider : IFoldingProvider
    {
        #region Fields

        private const string RegionStart = "#region";
        private const string RegionEnd = "#endregion";

        private readonly char _open;
        private readonly char _close;
        private readonly bool _regions;
        private readonly List<int> _openBraces = new List<int>();
        private readonly List<int> _openRegions = new List<int>();

        #endregion

        #region Methods

        public void GetFoldingRanges(CodeDocument document, LineTokenStore tokens, List<FoldingRange> ranges)
        {
            _openBraces.Clear();
            _openRegions.Clear();

            int lines = tokens != null ? Math.Min(document.LineCount, tokens.LineCount) : document.LineCount;

            for (var line = 0; line < lines; line++)
            {
                TextSpan span = document.GetLineSpan(line);

                if (tokens == null)
                {
                    for (int i = span.Start; i < span.End; i++) Visit(document, line, i - span.Start, document[i], ranges);

                    continue;
                }

                IReadOnlyList<Token> lineTokens = tokens.GetTokens(line);

                for (var t = 0; t < lineTokens.Count; t++)
                {
                    Token token = lineTokens[t];

                    if (token.Kind == TokenKind.Punctuation)
                    {
                        for (int column = token.Start; column < token.End && column < span.Length; column++)
                        {
                            Visit(document, line, column, document[span.Start + column], ranges);
                        }
                    }
                    else if (_regions && token.Kind == TokenKind.Preprocessor)
                    {
                        VisitDirective(document, line, span.Start + token.Start, Math.Min(token.End, span.Length) - token.Start, ranges);
                    }
                }
            }
        }

        private void Visit(CodeDocument document, int line, int column, char c, List<FoldingRange> ranges)
        {
            if (c == _open)
            {
                _openBraces.Add(HeaderFor(document, line, column));
            }
            else if (c == _close && _openBraces.Count > 0)
            {
                int start = _openBraces[_openBraces.Count - 1];

                _openBraces.RemoveAt(_openBraces.Count - 1);

                // The closing brace stays visible when it begins its line.
                int end = IsFirstOnLine(document, line, column) ? line - 1 : line;

                if (end > start) ranges.Add(new FoldingRange(start, end));
            }
        }

        private void VisitDirective(CodeDocument document, int line, int start, int length, List<FoldingRange> ranges)
        {
            string text = document.GetText(new TextSpan(start, Math.Max(0, length))).TrimStart();

            if (text.StartsWith(RegionEnd, StringComparison.Ordinal))
            {
                if (_openRegions.Count == 0) return;

                int header = _openRegions[_openRegions.Count - 1];

                _openRegions.RemoveAt(_openRegions.Count - 1);

                if (line > header) ranges.Add(new FoldingRange(header, line));
            }
            else if (text.StartsWith(RegionStart, StringComparison.Ordinal))
            {
                _openRegions.Add(line);
            }
        }

        // A brace that opens its line belongs to the declaration on the line above.
        private static int HeaderFor(CodeDocument document, int line, int column)
        {
            if (line == 0 || !IsFirstOnLine(document, line, column)) return line;

            return IndentationFoldingProvider.MeasureIndent(document, line - 1, 4) >= 0 ? line - 1 : line;
        }

        private static bool IsFirstOnLine(CodeDocument document, int line, int column)
        {
            int start = document.GetLineSpan(line).Start;

            for (var i = 0; i < column; i++)
            {
                if (!char.IsWhiteSpace(document[start + i])) return false;
            }

            return true;
        }

        #endregion

        #region Constructors

        /// <param name="open">The opening bracket.</param>
        /// <param name="close">The closing bracket.</param>
        /// <param name="regions">Whether <c>#region</c> and <c>#endregion</c> directives also fold.</param>
        public BracketFoldingProvider(char open = '{', char close = '}', bool regions = true)
        {
            _open = open;
            _close = close;
            _regions = regions;
        }

        #endregion
    }
}
