using System;
using System.Collections.Generic;

namespace Hitbox.Code.CSharp
{
    /// <summary>
    /// Works out the indentation of a new line of C#.
    /// </summary>
    /// <remarks>
    /// Deliberately simple: keep the current line's indent, and go one level deeper when the text
    /// left of the caret opens more brackets than it closes. That covers the case that matters,
    /// pressing Enter after an opening brace, without pretending to be a formatter.
    /// </remarks>
    public sealed class CSharpIndentation : IIndentationService
    {
        #region Fields

        /// <summary>A shared instance. The service keeps no state between calls.</summary>
        public static readonly CSharpIndentation Instance = new CSharpIndentation();

        #endregion

        #region Methods

        public string GetNewLineIndent(DocumentSnapshot snapshot, int offset, IndentOptions options)
        {
            LinePosition position = snapshot.GetPosition(offset);
            ReadOnlySpan<char> before = snapshot.GetLine(position.Line).Slice(0, position.Column);

            var indentLength = 0;

            while (indentLength < before.Length && (before[indentLength] == ' ' || before[indentLength] == '\t')) indentLength++;

            string indent = before.Slice(0, indentLength).ToString();

            LineState state = CSharpTokenizer.Instance.InitialState;

            for (var line = 0; line < position.Line; line++)
            {
                state = CSharpTokenizer.Instance.TokenizeLine(snapshot.GetLine(line), state, null);
            }

            var tokens = new List<Token>();
            LineState end = CSharpTokenizer.Instance.TokenizeLine(before, state, tokens);

            // Inside a block comment or a multi-line string the layout is the author's own.
            if (end != CSharpTokenizer.Instance.InitialState) return indent;

            var depth = 0;

            foreach (Token token in tokens)
            {
                if (token.Kind != TokenKind.Punctuation) continue;

                switch (before[token.Start])
                {
                    case '{':
                    case '(':
                    case '[':
                        depth++;
                        break;
                    case '}':
                    case ')':
                    case ']':
                        // A closer that had no opener on this line does not cancel a later opener.
                        if (depth > 0) depth--;
                        break;
                }
            }

            return depth > 0 ? indent + options.Unit : indent;
        }

        #endregion
    }
}
