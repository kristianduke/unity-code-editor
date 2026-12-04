using System;
using System.Collections.Generic;

namespace Hitbox.Code.Python
{
    /// <summary>
    /// What matters about one line of Python for indentation and for deciding whether a statement
    /// is finished, worked out from its tokens.
    /// </summary>
    /// <remarks>
    /// Both the indenter and the console's "is this complete?" check need the same few facts: how
    /// the bracket depth moved, what the last meaningful character was, and whether the line was
    /// left hanging. Getting them from the tokenizer means a colon inside a string or a bracket
    /// inside a comment is never mistaken for the real thing.
    /// </remarks>
    internal struct PythonLineScanner
    {
        #region Fields

        /// <summary>Opening brackets minus closing brackets on the line.</summary>
        public int DepthChange;

        /// <summary>The last character that is neither whitespace nor part of a comment, or '\0'.</summary>
        public char LastSignificant;

        /// <summary>True when the last meaningful token was punctuation rather than, say, a string.</summary>
        public bool LastIsPunctuation;

        /// <summary>True when the first token on the line is a decorator.</summary>
        public bool StartsWithDecorator;

        /// <summary>True when the line holds nothing but whitespace and comments.</summary>
        public bool IsBlank;

        /// <summary>Column of the first token, or -1 when the line has none.</summary>
        public int FirstTokenStart;

        /// <summary>Length of the first token.</summary>
        public int FirstTokenLength;

        /// <summary>The tokenizer state the line ended in.</summary>
        public LineState EndState;

        #endregion

        #region Properties

        /// <summary>True when the line ends with a colon that opens a block.</summary>
        public bool EndsWithColon => LastIsPunctuation && LastSignificant == ':';

        /// <summary>True when the line ends with a backslash that joins it to the next.</summary>
        public bool EndsWithBackslash => LastIsPunctuation && LastSignificant == '\\';

        #endregion

        #region Methods

        /// <summary>Scans one line.</summary>
        /// <param name="line">The line's characters.</param>
        /// <param name="startState">The tokenizer state at the start of the line.</param>
        /// <param name="scratch">A list to reuse for the line's tokens.</param>
        public static PythonLineScanner Scan(ReadOnlySpan<char> line, LineState startState, List<Token> scratch)
        {
            scratch.Clear();

            var result = new PythonLineScanner
            {
                EndState = PythonTokenizer.Instance.TokenizeLine(line, startState, scratch),
                IsBlank = true,
                FirstTokenStart = -1
            };

            for (var i = 0; i < scratch.Count; i++)
            {
                Token token = scratch[i];

                if (token.Kind == TokenKind.Comment) continue;

                if (result.IsBlank)
                {
                    result.IsBlank = false;
                    result.FirstTokenStart = token.Start;
                    result.FirstTokenLength = token.Length;
                    result.StartsWithDecorator = token.Kind == TokenKind.Decorator;
                }

                result.LastSignificant = line[token.End - 1];
                result.LastIsPunctuation = token.Kind == TokenKind.Punctuation;

                if (token.Kind != TokenKind.Punctuation) continue;

                switch (line[token.Start])
                {
                    case '(':
                    case '[':
                    case '{':
                        result.DepthChange++;
                        break;
                    case ')':
                    case ']':
                    case '}':
                        result.DepthChange--;
                        break;
                }
            }

            return result;
        }

        #endregion
    }
}
