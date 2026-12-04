using System;
using System.Collections.Generic;

namespace Hitbox.Code
{
    /// <summary>
    /// The folds an editor has closed, and the conversion between document lines and the rows
    /// they are drawn on once the hidden lines are taken out.
    /// </summary>
    /// <remarks>
    /// A fold inside a closed fold may itself be closed; it is remembered, and comes back
    /// closed when the outer one is opened. The lines hidden are the union of all of them.
    /// </remarks>
    internal sealed class LineFolds
    {
        #region Fields

        private readonly List<FoldingRange> _folded = new List<FoldingRange>();

        // The hidden lines as sorted, separate, inclusive runs.
        private readonly List<int> _hiddenStarts = new List<int>();
        private readonly List<int> _hiddenEnds = new List<int>();
        private readonly List<FoldingRange> _scratch = new List<FoldingRange>();

        #endregion

        #region Properties

        /// <summary>The closed folds, ordered by their first line.</summary>
        public IReadOnlyList<FoldingRange> Folded => _folded;

        /// <summary>How many lines are hidden in all.</summary>
        public int HiddenLineCount { get; private set; }

        /// <summary>True when nothing is folded.</summary>
        public bool IsEmpty => _folded.Count == 0;

        #endregion

        #region Methods

        /// <summary>Closes a fold. False when it was already closed or is not a fold at all.</summary>
        public bool Fold(FoldingRange range)
        {
            if (range.EndLine <= range.StartLine || range.StartLine < 0) return false;

            int index = IndexOf(range.StartLine);

            if (index >= 0 && _folded[index].Equals(range)) return false;

            if (index >= 0) _folded[index] = range;
            else _folded.Insert(~index, range);

            Rebuild();
            return true;
        }

        /// <summary>Opens the fold that starts on <paramref name="line"/>.</summary>
        public bool Unfold(int line)
        {
            int index = IndexOf(line);

            if (index < 0) return false;

            _folded.RemoveAt(index);
            Rebuild();
            return true;
        }

        /// <summary>Opens every fold that hides <paramref name="line"/>, so that it can be seen.</summary>
        public bool Reveal(int line)
        {
            var removed = false;

            for (int i = _folded.Count - 1; i >= 0; i--)
            {
                if (!_folded[i].Hides(line)) continue;

                _folded.RemoveAt(i);
                removed = true;
            }

            if (removed) Rebuild();

            return removed;
        }

        public bool Clear()
        {
            if (_folded.Count == 0) return false;

            _folded.Clear();
            Rebuild();
            return true;
        }

        /// <summary>True when the fold that starts on <paramref name="line"/> is closed.</summary>
        public bool IsFolded(int line)
        {
            return IndexOf(line) >= 0;
        }

        /// <summary>True when <paramref name="line"/> is inside a closed fold.</summary>
        public bool IsHidden(int line)
        {
            return FindRun(line) >= 0;
        }

        /// <summary>How many rows a document of <paramref name="lineCount"/> lines takes up.</summary>
        public int RowCount(int lineCount)
        {
            return Math.Max(1, lineCount - HiddenLineCount);
        }

        /// <summary>The row a line is drawn on. A hidden line gives the row of the line its
        /// fold is under.</summary>
        public int LineToRow(int line)
        {
            int hiddenBefore = 0;

            for (var i = 0; i < _hiddenStarts.Count; i++)
            {
                int start = _hiddenStarts[i];

                if (start > line) break;

                int end = _hiddenEnds[i];

                // Inside this run: drawn where the line before the run is.
                if (line <= end) return start - 1 - hiddenBefore;

                hiddenBefore += end - start + 1;
            }

            return line - hiddenBefore;
        }

        /// <summary>The line drawn on a row.</summary>
        public int RowToLine(int row)
        {
            int line = row;

            for (var i = 0; i < _hiddenStarts.Count; i++)
            {
                if (_hiddenStarts[i] > line) break;

                line += _hiddenEnds[i] - _hiddenStarts[i] + 1;
            }

            return line;
        }

        /// <summary>
        /// Moves the folds along with an edit to the document. A fold whose hidden lines the
        /// edit touched, or whose first line gained or lost a line break, is opened: what it
        /// hid has changed, and the user is working there.
        /// </summary>
        /// <param name="startLine">The line the edit starts on.</param>
        /// <param name="oldEndLine">The line the replaced text ended on, before the edit.</param>
        /// <param name="lineDelta">Lines the edit added, or removed when negative.</param>
        /// <param name="atLineStart">True for an insertion at the very start of
        /// <paramref name="startLine"/>, which pushes that line down rather than changing it.</param>
        /// <returns>True when anything changed.</returns>
        public bool Track(int startLine, int oldEndLine, int lineDelta, bool atLineStart)
        {
            if (_folded.Count == 0) return false;

            _scratch.Clear();

            var changed = false;

            foreach (FoldingRange fold in _folded)
            {
                bool before = oldEndLine < fold.StartLine || (atLineStart && startLine == fold.StartLine);

                if (before)
                {
                    if (lineDelta != 0) changed = true;

                    _scratch.Add(new FoldingRange(fold.StartLine + lineDelta, fold.EndLine + lineDelta));
                }
                else if (startLine > fold.EndLine || (startLine == fold.StartLine && oldEndLine == fold.StartLine && lineDelta == 0))
                {
                    // After it, or a change within its first line alone.
                    _scratch.Add(fold);
                }
                else
                {
                    changed = true;
                }
            }

            if (!changed) return false;

            _folded.Clear();

            foreach (FoldingRange fold in _scratch)
            {
                if (fold.StartLine >= 0 && fold.EndLine > fold.StartLine) _folded.Add(fold);
            }

            Rebuild();
            return true;
        }

        /// <summary>Drops folds that reach past the end of the document.</summary>
        public bool Clamp(int lineCount)
        {
            var changed = false;

            for (int i = _folded.Count - 1; i >= 0; i--)
            {
                if (_folded[i].EndLine < lineCount) continue;

                _folded.RemoveAt(i);
                changed = true;
            }

            if (changed) Rebuild();

            return changed;
        }

        private int IndexOf(int startLine)
        {
            int low = 0, high = _folded.Count - 1;

            while (low <= high)
            {
                int middle = (low + high) / 2;
                int value = _folded[middle].StartLine;

                if (value == startLine) return middle;
                if (value < startLine) low = middle + 1;
                else high = middle - 1;
            }

            return ~low;
        }

        private int FindRun(int line)
        {
            for (var i = 0; i < _hiddenStarts.Count; i++)
            {
                if (_hiddenStarts[i] > line) return -1;
                if (line <= _hiddenEnds[i]) return i;
            }

            return -1;
        }

        private void Rebuild()
        {
            _hiddenStarts.Clear();
            _hiddenEnds.Clear();
            HiddenLineCount = 0;

            // The folds are ordered by start, so their hidden runs are too; overlapping and
            // touching runs are merged.
            foreach (FoldingRange fold in _folded)
            {
                int start = fold.StartLine + 1;
                int end = fold.EndLine;
                int last = _hiddenEnds.Count - 1;

                if (last >= 0 && start <= _hiddenEnds[last] + 1)
                {
                    if (end > _hiddenEnds[last]) _hiddenEnds[last] = end;

                    continue;
                }

                _hiddenStarts.Add(start);
                _hiddenEnds.Add(end);
            }

            for (var i = 0; i < _hiddenStarts.Count; i++) HiddenLineCount += _hiddenEnds[i] - _hiddenStarts[i] + 1;
        }

        #endregion
    }
}
