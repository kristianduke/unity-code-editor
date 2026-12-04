using System.Collections.Generic;

namespace Hitbox.Code
{
    /// <summary>
    /// The offset at which each line of a document begins, kept up to date edit by edit.
    /// </summary>
    /// <remarks>
    /// Lines end at <c>'\n'</c> only; the document normalises every other line ending before text
    /// reaches here. An edit touches only the entries it covers and shifts the ones after it, so
    /// typing in a long file never rescans the whole text.
    /// </remarks>
    internal sealed class LineIndex
    {
        #region Fields

        private readonly List<int> _starts = new List<int> { 0 };
        private readonly List<int> _scratch = new List<int>();

        #endregion

        #region Properties

        /// <summary>Number of lines. A document always has at least one, even when empty.</summary>
        public int Count => _starts.Count;

        #endregion

        #region Methods

        /// <summary>Offset of the first character of <paramref name="line"/>.</summary>
        public int GetStart(int line)
        {
            return _starts[line];
        }

        /// <summary>The line that holds <paramref name="offset"/>.</summary>
        public int GetLine(int offset)
        {
            return Find(_starts, offset);
        }

        /// <summary>Throws the index away and rebuilds it from the whole text.</summary>
        public void Rebuild(string text)
        {
            _starts.Clear();
            _starts.Add(0);

            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') _starts.Add(i + 1);
            }
        }

        /// <summary>Updates the index for one edit.</summary>
        public void Apply(int start, int oldLength, string newText)
        {
            int line = GetLine(start);
            int oldEnd = start + oldLength;

            // A line start at s exists because of a newline at s - 1. The ones that came from the
            // removed text are exactly those with start < s <= oldEnd.
            int first = line + 1;
            int last = first;

            while (last < _starts.Count && _starts[last] <= oldEnd) last++;

            _starts.RemoveRange(first, last - first);

            _scratch.Clear();

            for (var i = 0; i < newText.Length; i++)
            {
                if (newText[i] == '\n') _scratch.Add(start + i + 1);
            }

            _starts.InsertRange(first, _scratch);

            int delta = newText.Length - oldLength;
            if (delta == 0) return;

            for (int i = first + _scratch.Count; i < _starts.Count; i++)
            {
                _starts[i] += delta;
            }
        }

        /// <summary>A copy of the line starts, for a snapshot to keep.</summary>
        public int[] ToArray()
        {
            return _starts.ToArray();
        }

        /// <summary>Index of the last entry that is not greater than <paramref name="offset"/>.</summary>
        internal static int Find(IReadOnlyList<int> starts, int offset)
        {
            var low = 0;
            int high = starts.Count - 1;

            while (low < high)
            {
                int middle = (low + high + 1) / 2;

                if (starts[middle] <= offset) low = middle;
                else high = middle - 1;
            }

            return low;
        }

        #endregion
    }
}
