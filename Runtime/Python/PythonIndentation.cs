using System;
using System.Collections.Generic;

namespace Hitbox.Code.Python
{
    /// <summary>
    /// Works out the indentation of a new line of Python.
    /// </summary>
    /// <remarks>
    /// In Python the indentation is the block structure, so getting Enter right matters more than
    /// in most languages. The rules are the ones every Python editor follows: keep the current
    /// line's indent, go one level deeper after a colon or an unclosed bracket, and come back one
    /// level after a statement that ends a block (<c>return</c>, <c>pass</c>, <c>break</c>,
    /// <c>continue</c>, <c>raise</c>).
    /// </remarks>
    public sealed class PythonIndentation : IIndentationService
    {
        #region Fields

        /// <summary>A shared instance. The service keeps no state between calls.</summary>
        public static readonly PythonIndentation Instance = new PythonIndentation();

        private static readonly WordSet BlockEnders = new WordSet("return", "pass", "break", "continue", "raise");

        #endregion

        #region Methods

        public string GetNewLineIndent(DocumentSnapshot snapshot, int offset, IndentOptions options)
        {
            LinePosition position = snapshot.GetPosition(offset);

            // Only what is left of the caret stays on this line, so only that decides the indent.
            ReadOnlySpan<char> before = snapshot.GetLine(position.Line).Slice(0, position.Column);

            var indentLength = 0;

            while (indentLength < before.Length && (before[indentLength] == ' ' || before[indentLength] == '\t')) indentLength++;

            string indent = before.Slice(0, indentLength).ToString();

            LineState state = PythonTokenizer.Instance.InitialState;

            for (var line = 0; line < position.Line; line++)
            {
                state = PythonTokenizer.Instance.TokenizeLine(snapshot.GetLine(line), state, null);
            }

            PythonLineScanner scan = PythonLineScanner.Scan(before, state, new List<Token>());

            // Inside a multi-line string the text is the author's own layout; leave it be.
            if (scan.EndState != PythonTokenizer.Instance.InitialState) return indent;

            if (scan.IsBlank) return indent;

            if (scan.EndsWithColon || scan.DepthChange > 0) return indent + options.Unit;

            if (scan.DepthChange == 0 && scan.FirstTokenStart >= 0 &&
                BlockEnders.Contains(before.Slice(scan.FirstTokenStart, scan.FirstTokenLength)))
            {
                return Dedent(indent, options);
            }

            return indent;
        }

        /// <summary>Removes one level from the end of an indent.</summary>
        private static string Dedent(string indent, IndentOptions options)
        {
            if (indent.Length == 0) return indent;

            if (indent[^1] == '\t') return indent.Substring(0, indent.Length - 1);

            int remove = Math.Min(options.IndentSize, indent.Length);
            var spaces = 0;

            while (spaces < remove && indent[indent.Length - 1 - spaces] == ' ') spaces++;

            return indent.Substring(0, indent.Length - spaces);
        }

        #endregion
    }
}
