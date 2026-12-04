using System;
using System.Collections.Generic;

namespace Hitbox.Code.Python
{
    /// <summary>
    /// Decides, from the text alone, whether what has been typed at a Python prompt is a whole
    /// statement yet.
    /// </summary>
    /// <remarks>
    /// An interactive console has to know when to run the input and when to show "..." and wait
    /// for more. CPython's own console asks its compiler, which has a special answer for "this could
    /// still become valid". Small embedded interpreters often have no such answer, so the decision
    /// is made here with the rules a person would use:
    /// <list type="number">
    /// <item>An open bracket, an unclosed triple-quoted string or a trailing backslash means more is coming.</item>
    /// <item>Once a line has opened a block (it ended in a colon, or it was a decorator), the
    /// statement ends at the first blank line, as it does in IDLE.</item>
    /// <item>Anything else is complete, and the interpreter gets to report whatever is wrong with it.</item>
    /// </list>
    /// </remarks>
    public static class PythonInputScanner
    {
        #region Methods

        /// <summary>
        /// Checks the lines entered since the last prompt.
        /// </summary>
        /// <param name="pending">The lines so far, joined by line breaks, the last being the one
        /// Enter was just pressed on.</param>
        public static ReplInputState Check(string pending)
        {
            if (string.IsNullOrWhiteSpace(pending)) return ReplInputState.Complete;

            ReadOnlySpan<char> text = CodeDocument.NormalizeLineEndings(pending).AsSpan();

            var scratch = new List<Token>();
            var depth = 0;
            var block = false;
            var lineCount = 0;

            LineState state = PythonTokenizer.Instance.InitialState;
            PythonLineScanner last = default;

            var start = 0;
            var lastLineIsEmpty = false;

            while (start <= text.Length)
            {
                int end = text.Slice(start).IndexOf('\n');
                end = end < 0 ? text.Length : start + end;

                bool insideString = state != PythonTokenizer.Instance.InitialState;
                int depthBefore = depth;

                ReadOnlySpan<char> line = text.Slice(start, end - start);

                last = PythonLineScanner.Scan(line, state, scratch);

                // A line holding only a comment is not the blank line that ends a block.
                lastLineIsEmpty = line.IsWhiteSpace();

                state = last.EndState;
                depth += last.DepthChange;
                lineCount++;

                // A colon only opens a block when it is not inside brackets, where it belongs to a
                // slice, a dict or a lambda.
                if (!insideString && depthBefore == 0 && last.StartsWithDecorator) block = true;
                if (depth == 0 && last.EndsWithColon) block = true;

                start = end + 1;
            }

            if (state != PythonTokenizer.Instance.InitialState) return ReplInputState.Incomplete;
            if (depth > 0) return ReplInputState.Incomplete;
            if (last.EndsWithBackslash) return ReplInputState.Incomplete;

            if (!block) return ReplInputState.Complete;

            return lineCount > 1 && lastLineIsEmpty ? ReplInputState.Complete : ReplInputState.Incomplete;
        }

        #endregion
    }
}
