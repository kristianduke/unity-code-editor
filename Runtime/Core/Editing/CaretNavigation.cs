using System;

namespace Hitbox.Code
{
    /// <summary>
    /// Caret movement worked out from the document alone, with no text layout involved.
    /// </summary>
    /// <remarks>
    /// The text field moves the caret itself whenever the caret is inside the lines it currently
    /// holds, and it does that better than this can: it knows where glyphs really are. These
    /// rules are for the cases it cannot handle, where the caret or part of the selection lies
    /// in a part of the document the field has not been given.
    /// </remarks>
    internal static class CaretNavigation
    {
        #region Methods

        /// <summary>One character back, treating a surrogate pair as one character.</summary>
        public static int Left(CodeDocument document, int offset)
        {
            if (offset <= 0) return 0;

            bool pair = offset >= 2 && char.IsLowSurrogate(document[offset - 1]) && char.IsHighSurrogate(document[offset - 2]);

            return offset - (pair ? 2 : 1);
        }

        /// <summary>One character forward, treating a surrogate pair as one character.</summary>
        public static int Right(CodeDocument document, int offset)
        {
            int length = document.Length;

            if (offset >= length) return length;

            bool pair = offset + 1 < length && char.IsHighSurrogate(document[offset]) && char.IsLowSurrogate(document[offset + 1]);

            return offset + (pair ? 2 : 1);
        }

        /// <summary>
        /// Up or down by whole lines, keeping to one column where the lines are long enough.
        /// </summary>
        /// <param name="preferredColumn">
        /// The column the caret is trying to stay in, or -1 to take it from
        /// <paramref name="offset"/>. Carried between calls so that passing through a short
        /// line does not lose the place.
        /// </param>
        public static int Vertical(CodeDocument document, int offset, int lineDelta, ref int preferredColumn)
        {
            LinePosition position = document.GetPosition(offset);

            if (preferredColumn < 0) preferredColumn = position.Column;

            int line = position.Line + lineDelta;

            if (line < 0) return 0;
            if (line >= document.LineCount) return document.Length;

            int target = document.GetOffset(new LinePosition(line, preferredColumn));

            // Never land between the halves of a surrogate pair.
            if (target > 0 && target < document.Length && char.IsLowSurrogate(document[target]) && char.IsHighSurrogate(document[target - 1])) target--;

            return target;
        }

        /// <summary>The start of the line <paramref name="offset"/> is on.</summary>
        public static int LineStart(CodeDocument document, int offset)
        {
            return document.GetLineSpan(document.GetPosition(offset).Line).Start;
        }

        /// <summary>The end of the line <paramref name="offset"/> is on, before its line break.</summary>
        public static int LineEnd(CodeDocument document, int offset)
        {
            return document.GetLineSpan(document.GetPosition(offset).Line).End;
        }

        /// <summary>Back to the start of the word before <paramref name="offset"/>.</summary>
        public static int WordLeft(CodeDocument document, int offset)
        {
            int i = Math.Min(offset, document.Length);

            while (i > 0 && Classify(document[i - 1]) == CharClass.Space) i--;

            if (i == 0) return 0;

            CharClass run = Classify(document[i - 1]);

            while (i > 0 && Classify(document[i - 1]) == run) i--;

            return i;
        }

        /// <summary>Forward to the end of the word after <paramref name="offset"/>.</summary>
        public static int WordRight(CodeDocument document, int offset)
        {
            int length = document.Length;
            int i = Math.Max(0, offset);

            while (i < length && Classify(document[i]) == CharClass.Space) i++;

            if (i >= length) return length;

            CharClass run = Classify(document[i]);

            while (i < length && Classify(document[i]) == run) i++;

            return i;
        }

        private static CharClass Classify(char c)
        {
            if (char.IsWhiteSpace(c)) return CharClass.Space;
            if (char.IsLetterOrDigit(c) || c == '_' || char.IsSurrogate(c)) return CharClass.Word;

            return CharClass.Symbol;
        }

        #endregion

        #region Types

        private enum CharClass
        {
            Space,
            Word,
            Symbol
        }

        #endregion
    }
}
