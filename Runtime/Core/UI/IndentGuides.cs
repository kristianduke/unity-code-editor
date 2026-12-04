using System;

namespace Hitbox.Code
{
    /// <summary>
    /// Works out where indent guides go: how deep each line is indented, how wide one level
    /// of indentation is, and which block the caret is in.
    /// </summary>
    /// <remarks>
    /// A guide is drawn at every multiple of the indent width short of a line's indent. A
    /// blank line takes the indent of the next line with text on it, so the guides of a block
    /// run on through the blank lines inside it but stop at the blank lines after it.
    /// </remarks>
    internal sealed class IndentGuides
    {
        #region Fields

        private const int MaxDetectedStep = 8;

        private int[] _indents = Array.Empty<int>();
        private int _lineCount;
        private readonly int[] _stepVotes = new int[MaxDetectedStep + 1];

        #endregion

        #region Properties

        /// <summary>Columns in one level of indentation.</summary>
        public int Step { get; private set; } = 4;

        public int LineCount => _lineCount;

        #endregion

        #region Methods

        /// <summary>
        /// Measures every line of a document. The indent width is the one the document uses
        /// most, or <paramref name="fallbackStep"/> when it does not show one.
        /// </summary>
        public void Rebuild(CodeDocument document, int tabSize, int fallbackStep)
        {
            _lineCount = document.LineCount;

            if (_indents.Length < _lineCount) _indents = new int[Math.Max(_lineCount, _indents.Length * 2)];

            Array.Clear(_stepVotes, 0, _stepVotes.Length);

            var previous = 0;

            for (var line = 0; line < _lineCount; line++)
            {
                int indent = IndentationFoldingProvider.MeasureIndent(document, line, tabSize);

                _indents[line] = indent;

                if (indent < 0) continue;

                int step = indent - previous;

                if (step > 0 && step <= MaxDetectedStep) _stepVotes[step]++;

                previous = indent;
            }

            // Blank lines, last to first, take the indent of the next line with text.
            var next = 0;

            for (int line = _lineCount - 1; line >= 0; line--)
            {
                if (_indents[line] < 0) _indents[line] = next;
                else next = _indents[line];
            }

            var best = 0;

            for (var step = 1; step <= MaxDetectedStep; step++)
            {
                if (_stepVotes[step] > _stepVotes[best]) best = step;
            }

            Step = best > 0 ? best : Math.Max(1, fallbackStep);
        }

        /// <summary>A line's indent in columns, a blank line's being that of the next line with text.</summary>
        public int GetIndent(int line)
        {
            return line >= 0 && line < _lineCount ? _indents[line] : 0;
        }

        /// <summary>How many guides a line has.</summary>
        public int GetGuideCount(int line)
        {
            int indent = GetIndent(line);

            return indent > 0 ? (indent - 1) / Step + 1 : 0;
        }

        /// <summary>
        /// The block the caret is in: the one whose first line it is on, or else the innermost
        /// one around it.
        /// </summary>
        /// <param name="column">The column of the block's guide.</param>
        /// <param name="firstLine">The first line inside the block.</param>
        /// <param name="lastLine">The last line inside the block.</param>
        /// <returns>False when the caret is in no block.</returns>
        public bool TryGetActiveBlock(int caretLine, out int column, out int firstLine, out int lastLine)
        {
            column = -1;
            firstLine = -1;
            lastLine = -1;

            if (caretLine < 0 || caretLine >= _lineCount) return false;

            int indent = _indents[caretLine];
            int from;

            if (caretLine + 1 < _lineCount && _indents[caretLine + 1] > indent && indent % Step == 0)
            {
                // On the line that opens a block: the block it opens.
                column = indent;
                from = caretLine + 1;
            }
            else if (indent > 0)
            {
                column = (indent - 1) / Step * Step;
                from = caretLine;
            }
            else
            {
                return false;
            }

            firstLine = from;
            lastLine = from;

            while (firstLine > 0 && _indents[firstLine - 1] > column) firstLine--;
            while (lastLine + 1 < _lineCount && _indents[lastLine + 1] > column) lastLine++;

            return true;
        }

        #endregion
    }
}
