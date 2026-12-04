using System;
using System.Collections.Generic;

namespace Hitbox.Code
{
    /// <summary>
    /// The run of rows that the text field currently holds, and the conversion between
    /// document offsets and the field's caret indices.
    /// </summary>
    /// <remarks>
    /// Unity's text field lays out and re-meshes all of its text on every change: measured at
    /// about 3 ms per 100 lines of code per keystroke on a desktop machine, whether or not the
    /// text is coloured. A whole file in the field is therefore only pleasant up to a few
    /// hundred lines. Instead the field is given the lines on screen plus a margin either side,
    /// and this class keeps track of which lines those are.
    /// <para>
    /// Lines inside a closed fold are not given to the field at all. The window is then made of
    /// several runs of whole lines (segments), joined by the line break that ends the last
    /// hidden line of each fold. That one break stands in, in the field, for the whole fold; an
    /// edit that removes it removes only it, never the hidden lines.
    /// </para>
    /// <para>
    /// The field also counts caret positions in code points, not in UTF-16 units, so a surrogate
    /// pair (most emoji) is one step for the caret but two characters in the string. The
    /// conversion here is exact, and free when the window holds no pairs, which is nearly always.
    /// </para>
    /// </remarks>
    internal sealed class TextWindow
    {
        #region Fields

        private readonly List<int> _pairs = new List<int>();
        private readonly List<int> _lines = new List<int>();
        private readonly List<Segment> _segments = new List<Segment>();
        private readonly System.Text.StringBuilder _builder = new System.Text.StringBuilder();

        #endregion

        #region Properties

        /// <summary>The row of the window's first line.</summary>
        public int FirstRow { get; private set; }

        /// <summary>The row of the window's last line.</summary>
        public int LastRow => FirstRow + LineCount - 1;

        /// <summary>The first document line in the window.</summary>
        public int FirstLine => _lines.Count > 0 ? _lines[0] : 0;

        /// <summary>How many lines the window holds, which is how many rows it covers. Never less than one.</summary>
        public int LineCount => Math.Max(1, _lines.Count);

        /// <summary>The last document line in the window.</summary>
        public int LastLine => _lines.Count > 0 ? _lines[_lines.Count - 1] : 0;

        /// <summary>Document offset of the window's first character.</summary>
        public int Start { get; private set; }

        /// <summary>Document offset just past the window's last character. The line break
        /// after the last line is not part of the window.</summary>
        public int End { get; private set; }

        /// <summary>True when lines between <see cref="Start"/> and <see cref="End"/> are folded away.</summary>
        public bool HasGaps => _segments.Count > 1;

        /// <summary>The window's text: exactly what the field should contain.</summary>
        public string Text { get; private set; } = string.Empty;

        /// <summary>The largest caret index the field accepts for this text.</summary>
        public int MaxFieldIndex => Text.Length - _pairs.Count;

        #endregion

        #region Methods

        /// <summary>Moves the window to the given lines, clamped to the document, with nothing folded.</summary>
        public void Set(CodeDocument document, int firstLine, int lastLine)
        {
            Set(document, null, firstLine, lastLine);
        }

        /// <summary>
        /// Moves the window to the given rows, clamped to the document. Without
        /// <paramref name="folds"/> a row is simply a line.
        /// </summary>
        public void Set(CodeDocument document, LineFolds folds, int firstRow, int lastRow)
        {
            int rows = folds != null ? folds.RowCount(document.LineCount) : document.LineCount;
            int max = rows - 1;

            firstRow = Math.Max(0, Math.Min(firstRow, max));
            lastRow = Math.Max(firstRow, Math.Min(lastRow, max));

            FirstRow = firstRow;

            _lines.Clear();
            _segments.Clear();
            _builder.Clear();

            int previous = -2;

            for (int row = firstRow; row <= lastRow; row++)
            {
                int line = folds != null ? folds.RowToLine(row) : row;
                TextSpan span = document.GetLineSpan(line);

                _lines.Add(line);

                if (line == previous + 1)
                {
                    // Continues the current segment, line break and all.
                    Segment last = _segments[_segments.Count - 1];

                    last.DocumentEnd = span.End;
                    _segments[_segments.Count - 1] = last;
                }
                else
                {
                    // A new segment starts with the line break before its first line: that
                    // break ends the last hidden line, and is what the field shows between
                    // the folded line and this one.
                    int start = _segments.Count == 0 ? span.Start : span.Start - 1;

                    _segments.Add(new Segment { DocumentStart = start, DocumentEnd = span.End });
                }

                previous = line;
            }

            for (var i = 0; i < _segments.Count; i++)
            {
                Segment segment = _segments[i];

                segment.TextStart = _builder.Length;
                _segments[i] = segment;

                _builder.Append(document.GetText(TextSpan.FromBounds(segment.DocumentStart, segment.DocumentEnd)));
            }

            Start = _segments[0].DocumentStart;
            End = _segments[_segments.Count - 1].DocumentEnd;
            Text = _builder.ToString();

            _pairs.Clear();

            for (var i = 0; i + 1 < Text.Length; i++)
            {
                if (char.IsHighSurrogate(Text[i]) && char.IsLowSurrogate(Text[i + 1]))
                {
                    _pairs.Add(i);
                    i++;
                }
            }
        }

        /// <summary>The document line on one of the window's rows, counted from the window's first.</summary>
        public int GetLine(int windowRow)
        {
            return _lines.Count == 0 ? 0 : _lines[Math.Max(0, Math.Min(windowRow, _lines.Count - 1))];
        }

        /// <summary>True when the window holds every row from <paramref name="firstRow"/> to
        /// <paramref name="lastRow"/>.</summary>
        public bool Covers(int firstRow, int lastRow)
        {
            return firstRow >= FirstRow && lastRow <= LastRow;
        }

        /// <summary>True when <paramref name="offset"/> is a position the field shows, the
        /// ends of each run of lines included.</summary>
        public bool Contains(int offset)
        {
            for (var i = 0; i < _segments.Count; i++)
            {
                Segment segment = _segments[i];

                // A segment after a fold begins with the hidden line's break, which is not a
                // place the caret can be shown.
                int first = i == 0 ? segment.DocumentStart : segment.DocumentStart + 1;

                if (offset < first) return false;
                if (offset <= segment.DocumentEnd) return true;
            }

            return false;
        }

        /// <summary>
        /// The field's caret index for a document offset. An offset outside the window gives
        /// the index of the window end nearest to it, and one inside a fold the end of the
        /// line the fold is under.
        /// </summary>
        public int ToFieldIndex(int offset)
        {
            int index = ToStringIndex(offset);

            return index - CountPairsStartingBefore(index);
        }

        /// <summary>The document offset for one of the field's caret indices.</summary>
        public int ToDocumentOffset(int fieldIndex)
        {
            return StringIndexToOffset(FieldIndexToStringIndex(fieldIndex), false);
        }

        /// <summary>
        /// The document offset of the character at an index of <see cref="Text"/>. Where two
        /// segments meet, the character there is the line break that ends a fold.
        /// </summary>
        public int CharacterOffset(int stringIndex)
        {
            return StringIndexToOffset(stringIndex, true);
        }

        /// <summary>
        /// Works out the edit that turns the window's text into <paramref name="fieldText"/>,
        /// in document offsets, by trimming what the two have in common at each end.
        /// </summary>
        /// <returns>False when the two are the same.</returns>
        public bool TryGetEdit(string fieldText, out TextChange change)
        {
            string old = Text;
            int limit = Math.Min(old.Length, fieldText.Length);
            var prefix = 0;

            while (prefix < limit && old[prefix] == fieldText[prefix]) prefix++;

            var suffix = 0;

            while (suffix < limit - prefix && old[old.Length - 1 - suffix] == fieldText[fieldText.Length - 1 - suffix]) suffix++;

            int removed = old.Length - prefix - suffix;
            int inserted = fieldText.Length - prefix - suffix;

            if (removed == 0 && inserted == 0)
            {
                change = default;
                return false;
            }

            // Removed text runs from its first character to just past its last. Text put in
            // where a fold meets the next line goes at the end of the folded line, as it
            // appears to.
            int start = StringIndexToOffset(prefix, removed > 0);
            int end = removed > 0 ? StringIndexToOffset(prefix + removed, false) : start;

            change = new TextChange(start, end - start, fieldText.Substring(prefix, inserted));
            return true;
        }

        /// <summary>
        /// Decides which rows the window should hold.
        /// </summary>
        /// <param name="rowCount">Rows in the document: its lines, less those folded away.</param>
        /// <param name="viewFirst">First row on screen.</param>
        /// <param name="viewLast">Last row on screen.</param>
        /// <param name="margin">Rows to keep ready above and below the screen.</param>
        /// <param name="current">The window as it is, to be kept while it still serves.</param>
        /// <param name="first">First row the window should hold.</param>
        /// <param name="last">Last row the window should hold.</param>
        /// <returns>True when the window has to move.</returns>
        /// <remarks>
        /// A document short enough to fit in one window is simply shown whole, which avoids
        /// all re-windowing for the common small file. Otherwise the window moves only once
        /// the screen has come within half a margin of its edge, so scrolling a few lines
        /// costs nothing and a long scroll re-fills the field about once per margin.
        /// </remarks>
        public static bool Plan(int rowCount, int viewFirst, int viewLast, int margin, TextWindow current, out int first, out int last)
        {
            int max = Math.Max(0, rowCount - 1);

            viewFirst = Math.Max(0, Math.Min(viewFirst, max));
            viewLast = Math.Max(viewFirst, Math.Min(viewLast, max));
            margin = Math.Max(1, margin);

            int visible = viewLast - viewFirst + 1;

            if (rowCount <= visible + margin * 2)
            {
                first = 0;
                last = max;
            }
            else
            {
                int slack = margin / 2;
                int needFirst = Math.Max(0, viewFirst - slack);
                int needLast = Math.Min(max, viewLast + slack);

                if (current != null && current.Covers(needFirst, needLast) && current.LineCount <= visible + margin * 3)
                {
                    first = current.FirstRow;
                    last = current.LastRow;
                }
                else
                {
                    first = Math.Max(0, viewFirst - margin);
                    last = Math.Min(max, viewLast + margin);
                }
            }

            return current == null || first != current.FirstRow || last != current.LastRow;
        }

        private int ToStringIndex(int offset)
        {
            if (_segments.Count == 0) return 0;
            if (offset <= Start) return 0;

            for (var i = 0; i < _segments.Count; i++)
            {
                Segment segment = _segments[i];

                if (offset <= segment.DocumentEnd)
                {
                    // Before this segment's first line: inside the fold that precedes it, which
                    // the field shows as the end of the folded line.
                    if (i > 0 && offset <= segment.DocumentStart) return segment.TextStart;

                    return segment.TextStart + (offset - segment.DocumentStart);
                }
            }

            return Text.Length;
        }

        // Where two segments meet, the string index is both the end of the folded line and the
        // start of the line break after the fold. Positions take the first; characters the second.
        private int StringIndexToOffset(int index, bool character)
        {
            if (_segments.Count == 0) return Start;

            index = Math.Max(0, Math.Min(index, Text.Length));

            for (var i = 0; i < _segments.Count; i++)
            {
                Segment segment = _segments[i];
                int textEnd = segment.TextStart + (segment.DocumentEnd - segment.DocumentStart);
                bool last = i == _segments.Count - 1;

                if (index < textEnd || (index == textEnd && (!character || last)))
                {
                    return segment.DocumentStart + (index - segment.TextStart);
                }
            }

            return End;
        }

        private int FieldIndexToStringIndex(int fieldIndex)
        {
            fieldIndex = Math.Max(0, Math.Min(fieldIndex, MaxFieldIndex));

            // The pair that starts at string index p is the caret's step number p - i, where i
            // is how many pairs come before it. Each pair that the caret has passed adds one to
            // the string index.
            var passed = 0;

            while (passed < _pairs.Count && _pairs[passed] - passed < fieldIndex) passed++;

            return fieldIndex + passed;
        }

        private int CountPairsStartingBefore(int stringIndex)
        {
            var count = 0;

            while (count < _pairs.Count && _pairs[count] < stringIndex) count++;

            return count;
        }

        #endregion

        #region Types

        private struct Segment
        {
            public int DocumentStart;
            public int DocumentEnd;
            public int TextStart;
        }

        #endregion
    }
}
