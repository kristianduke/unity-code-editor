using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    // Where things are: line heights, the scrolled canvas, the line numbers, the current-line
    // highlight, and scrolling the caret into view.
    public sealed partial class CodeEditorElement
    {
        #region Fields

        private const float FallbackLineHeight = 17f;
        private const float FallbackViewportHeight = 600f;
        private const float GutterPadding = 18f;
        private const int LineHeightSamples = 8;
        private const int MaxRevealAttempts = 4;
        private const int MaxScrollRestoreAttempts = 20;
        private const int MetricCount = 100;

        // A hundred characters, and a hundred lines, measured to find the font's metrics.
        private static readonly string MetricColumns = new string('0', MetricCount);
        private static readonly string MetricLines = string.Join("\n", Enumerable.Repeat("0", MetricCount));

        private readonly List<float> _lineBottoms = new List<float>();
        private readonly List<Label> _lineLabels = new List<Label>();
        private readonly List<int> _labelLines = new List<int>();

        private float _lineHeight = FallbackLineHeight;
        private float _lineHeightEstimate;
        private float _charWidth = 8f;
        private float _caretDrop = float.NaN;
        private float _contentWidth;
        private Vector2 _textOffset;
        private int _gutterDigits;

        private bool _metricsDirty = true;
        private bool _layoutCurrent;
        private bool _geometryDirty = true;
        private bool _decorDirty = true;
        private bool _revealPending;
        private int _revealAttempts;
        private Vector2? _scrollRestore;
        private int _scrollRestoreAttempts;
        private int _fitMinLines;
        private int _fitMaxLines;
        private float _fittedHeight;

        #endregion

        #region Methods

        // Runs each time the field's text has been laid out and meshed. Only from then on do
        // the field's answers about caret positions describe the text it now holds.
        private void OnTextMeshed(MeshGenerationContext context)
        {
            _layoutCurrent = true;
            _decorDirty = true;
        }

        private void InvalidateGeometry()
        {
            _layoutCurrent = false;
            _geometryDirty = true;
            _lineBottoms.Clear();
        }

        // The line height and character width, as soon as the font is known. Measuring rounds
        // to whole pixels, so a long run of characters and of lines is measured and divided:
        // the rounding is then a hundredth of a pixel per character or line. Where the field
        // can say where any index is drawn (Unity 6000.3 and newer) the line height is also
        // refined from real caret positions once the text has been laid out.
        private void EnsureMetrics()
        {
            if (!_metricsDirty || !(_text.resolvedStyle.fontSize > 0f)) return;

            const VisualElement.MeasureMode free = VisualElement.MeasureMode.Undefined;

            float one = _text.MeasureTextSize("0", 0f, free, 0f, free).y;
            float many = _text.MeasureTextSize(MetricLines, 0f, free, 0f, free).y;
            float wide = _text.MeasureTextSize(MetricColumns, 0f, free, 0f, free).x;

            // Before the first layout some versions of Unity measure nothing (NaN). Keep the
            // fallback metrics and measure again on the next tick.
            if (!IsUsable(one) || !IsUsable(many) || !IsUsable(wide)) return;

            _metricsDirty = false;
            _charWidth = wide / MetricCount;

            _gutterDigits = 0;
            _decorDirty = true;

            // Styles resolve again for reasons that leave the font alone (gaining focus is
            // one). The estimate must then not replace the exact height found since: the two
            // differ by a fraction of a pixel, which far down a long file is many lines.
            float estimate = (many - one) / (MetricCount - 1);

            if (estimate <= 1f || Math.Abs(estimate - _lineHeightEstimate) < 0.01f) return;

            _lineHeightEstimate = estimate;
            _caretDrop = float.NaN;
            _geometryDirty = true;

            SetLineHeight(estimate);
        }

        private void RefreshGeometry()
        {
            _geometryDirty = false;
            _textOffset = _text.ChangeCoordinatesTo(_field, Vector2.zero);

            // A line that needs a fallback font (an emoji, some scripts) is taller than the
            // rest, never shorter, so the smallest step between lines is the true line height.
            int samples = Math.Min(_window.LineCount, LineHeightSamples);
            float smallest = float.MaxValue;

            for (var i = 1; i < samples; i++)
            {
                float step = GetLineBottom(i) - GetLineBottom(i - 1);

                if (step > 1f) smallest = Math.Min(smallest, step);
            }

            if (smallest < float.MaxValue) SetLineHeight(smallest);

            // How far below a line's top the field reports the caret, taken from a line known
            // to be of ordinary height.
            if (IsPlainLine(_window.FirstLine)) _caretDrop = GetLineBottom(0) - _text.resolvedStyle.paddingTop;

            UpdateContentWidth();
        }

        private bool IsPlainLine(int line)
        {
            TextSpan span = _document.GetLineSpan(line);

            for (int i = span.Start; i < span.End; i++)
            {
                if (_document[i] > '~') return false;
            }

            return true;
        }

        // A measurement that can be used: a real number of pixels, not NaN or infinite.
        private static bool IsUsable(float size)
        {
            return size > 0f && !float.IsInfinity(size);
        }

        private void SetLineHeight(float lineHeight)
        {
            if (!(lineHeight > 1f) || float.IsInfinity(lineHeight)) return;
            if (Math.Abs(lineHeight - _lineHeight) < 0.01f) return;

            // Keep the same line at the top of the screen across the change.
            float topLine = _scroll.scrollOffset.y / _lineHeight;

            _lineHeight = lineHeight;

            UpdateCanvasSize();
            PlaceField();
            _colorizer.Refresh();

            Vector2 offset = _scroll.scrollOffset;

            offset.y = topLine * lineHeight;
            _scroll.scrollOffset = offset;
            _decorDirty = true;
        }

        private void UpdateCanvasSize()
        {
            // One spare line under the last, so the last line never sits on the scrollbar.
            // An editor fitted to its text has no vertical scrollbar until the text outgrows
            // it, and a spare line there would only be a gap.
            int rows = RowCount;
            bool fitted = _fitMaxLines > 0 && rows <= _fitMaxLines;

            _canvas.style.height = (rows + (fitted ? 0 : 1)) * _lineHeight;

            // An editor that is as tall as its text has nothing to scroll to vertically. Left
            // to decide for itself, the scroll view can show that bar for a moment while the
            // height catches up, which narrows the view, which brings out the other bar,
            // which shortens the view: the two then keep each other on screen.
            ScrollerVisibility vertical = fitted ? ScrollerVisibility.Hidden : ScrollerVisibility.Auto;

            if (_scroll.verticalScrollerVisibility != vertical) _scroll.verticalScrollerVisibility = vertical;

            UpdateFittedHeight();
        }

        // Gives the element the height of its text, within the limits asked for. Everything
        // round the text that takes height is added: the element's own border and padding,
        // and the horizontal scrollbar while a long line has brought it out.
        private void UpdateFittedHeight()
        {
            if (_fitMaxLines <= 0) return;

            int lines = Mathf.Clamp(RowCount, _fitMinLines, _fitMaxLines);
            float height = lines * _lineHeight;

            IResolvedStyle resolved = resolvedStyle;

            height += Finite(resolved.borderTopWidth) + Finite(resolved.borderBottomWidth) + Finite(resolved.paddingTop) + Finite(resolved.paddingBottom);

            Scroller scroller = _scroll.horizontalScroller;

            if (scroller.resolvedStyle.display != DisplayStyle.None) height += Finite(scroller.layout.height);

            // A pixel to spare, so rounding never leaves the text a fraction too tall to fit.
            height = Mathf.Ceil(height) + 1f;

            if (Math.Abs(height - _fittedHeight) < 0.5f) return;

            _fittedHeight = height;
            style.height = height;
        }

        private static float Finite(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
        }

        // The canvas has to be as wide as the longest line or there is nothing to scroll to.
        // The field cannot report that directly, but it can say where the longest line ends.
        private void UpdateContentWidth()
        {
            int longest = -1, longestLength = -1;

            for (var row = 0; row < _window.LineCount; row++)
            {
                int line = _window.GetLine(row);
                int length = _document.GetLineSpan(line).Length;

                if (length > longestLength)
                {
                    longestLength = length;
                    longest = line;
                }
            }

            if (longest < 0) return;

            int end = _document.GetLineSpan(longest).End;
            float width = _textOffset.x + GetCaretPosition(end).x + Finite(_text.resolvedStyle.paddingRight);

            // Only ever widened while the same document is shown. Narrowing it as shorter
            // lines scroll in would make the horizontal scrollbar jump about.
            bool whole = _window.LineCount == RowCount;

            if (!whole && width <= _contentWidth) return;
            if (Math.Abs(width - _contentWidth) < 0.5f) return;

            _contentWidth = width;
            UpdateCanvasWidth();
        }

        // The canvas holds only absolutely placed children, so it has no width of its own:
        // it is given the wider of the visible area and the longest line.
        private void UpdateCanvasWidth()
        {
            float viewport = _scroll.contentViewport.layout.width;

            if (float.IsNaN(viewport)) viewport = 0f;

            _canvas.style.width = Math.Max(viewport, _contentWidth);
        }

        private void PlaceField()
        {
            _field.style.top = _window.FirstRow * _lineHeight;
        }

        // The rows on screen. A row is a line, once the lines inside folds are taken out.
        private void GetVisibleRows(out int first, out int last)
        {
            float viewport = _scroll.contentViewport.layout.height;

            if (float.IsNaN(viewport) || viewport <= 0f) viewport = FallbackViewportHeight;

            float top = _scroll.scrollOffset.y;
            int max = RowCount - 1;

            first = Math.Max(0, Math.Min((int)Math.Floor(top / _lineHeight), max));
            last = Math.Max(first, Math.Min((int)Math.Floor((top + viewport) / _lineHeight), max));
        }

        // The document lines at the top and bottom of the screen. Lines between them may be
        // folded away.
        private void GetVisibleLines(out int first, out int last)
        {
            GetVisibleRows(out int firstRow, out int lastRow);

            first = _folds.RowToLine(firstRow);
            last = _folds.RowToLine(lastRow);
        }

        // Y of the caret's lower end on a line of the window, in the text element's space.
        private float GetLineBottom(int windowLine)
        {
            while (_lineBottoms.Count < _window.LineCount) _lineBottoms.Add(float.NaN);

            float bottom = _lineBottoms[windowLine];

            if (float.IsNaN(bottom))
            {
                int start = _document.GetLineSpan(_window.GetLine(windowLine)).Start;

                bottom = GetCaretPosition(start).y;
                _lineBottoms[windowLine] = bottom;
            }

            return bottom;
        }

        /// <summary>
        /// Top of a document line in the canvas. Exact for a line the field holds and has laid
        /// out, and row number times line height for any other. A line inside a fold is drawn
        /// on the row of the line the fold is under.
        /// </summary>
        private float GetLineTop(int line)
        {
            int row = _folds.LineToRow(line);
            bool known = _layoutCurrent && _windowValid && !float.IsNaN(_caretDrop) && row >= _window.FirstRow && row <= _window.LastRow;

            if (!known) return row * _lineHeight;

            return _window.FirstRow * _lineHeight + _textOffset.y + GetLineBottom(row - _window.FirstRow) - _caretDrop;
        }

        /// <summary>
        /// How far from the canvas's left edge a document offset is drawn. Exact for text the
        /// field holds and has laid out; otherwise counted in columns, which is right for
        /// anything a monospaced font draws one column wide.
        /// </summary>
        private float GetOffsetX(int offset)
        {
            if (_layoutCurrent && _windowValid && _window.Contains(offset))
            {
                return _textOffset.x + GetCaretPosition(offset).x;
            }

            return _textOffset.x + Finite(_text.resolvedStyle.paddingLeft) + CountColumns(offset) * _charWidth;
        }

        // How many columns of the monospaced grid lie before an offset on its line, with tabs
        // reaching to the next tab stop.
        private int CountColumns(int offset)
        {
            int start = offset - _document.GetPosition(offset).Column;
            int tab = _indentOptions.TabSize;
            var columns = 0;

            for (int i = start; i < offset; i++)
            {
                columns = _document[i] == '\t' ? (columns / tab + 1) * tab : columns + 1;
            }

            return columns;
        }

        /// <summary>
        /// Where the field draws the caret's lower end before a document offset, in the text
        /// element's space. The offset must be on a line the field holds.
        /// </summary>
        private Vector2 GetCaretPosition(int offset)
        {
#if UNITY_6000_3_OR_NEWER
            return _fieldSelection.GetCursorPositionFromStringIndex(_window.ToFieldIndex(offset));
#else
            return GetGridCaretPosition(offset);
#endif
        }

        /// <summary>
        /// Where the caret before an offset falls on the grid of a monospaced font: columns
        /// times the character width across, rows times the line height down.
        /// </summary>
        /// <remarks>
        /// Before Unity 6000.3 a text field can only say where its own caret is, not where any
        /// other index is drawn, so every position is worked out this way. It is exact for text
        /// a monospaced font draws one column per character; a character from a fallback font
        /// (an emoji, some scripts) can be wider, and the rest of its line is then drawn a little
        /// further right than reported.
        /// </remarks>
        internal Vector2 GetGridCaretPosition(int offset)
        {
            int line = _document.GetPosition(offset).Line;
            int windowLine = _folds.LineToRow(line) - _window.FirstRow;
            float x = Finite(_text.resolvedStyle.paddingLeft) + CountColumns(offset) * _charWidth;
            float y = Finite(_text.resolvedStyle.paddingTop) + (windowLine + 1) * _lineHeight;

            return new Vector2(x, y);
        }

        private void OnScrolled(float value)
        {
            ClearHover();
            HideCompletions();
            PlanWindow(false);
            UpdateDiagnosticMarks();
            UpdateGutter();
            UpdateFoldMarks();
            UpdateIndentGuides();
            UpdateCurrentLine();
            UpdateDebugDecorations();
        }

        private void OnViewportResized(GeometryChangedEvent evt)
        {
            UpdateCanvasWidth();
            UpdateFittedHeight();
            PlanWindow(false);
            _decorDirty = true;
        }

        // A click on the editor that misses the text (below the last line, say) still means
        // "edit here".
        private void OnBackgroundPointerDown(PointerDownEvent evt)
        {
            if (evt.target is VisualElement target && (target == _field || _field.Contains(target))) return;

            _field.Focus();
        }

        // Line numbers are a small pool of labels that are moved and relabelled as lines scroll
        // past, one per visible row. A label keeps its line for as long as that line is on
        // screen on the same row, so scrolling by a line retypes one label, not all of them.
        private void UpdateGutter()
        {
            if (!_showLineNumbers || !_bound) return;

            GetVisibleRows(out int first, out int last);

            int needed = last - first + 2;

            if (_lineLabels.Count < needed)
            {
                while (_lineLabels.Count < needed)
                {
                    var label = new Label { pickingMode = PickingMode.Ignore };

                    label.AddToClassList(LineNumberClassName);
                    label.style.fontSize = FontSizeStyle;
                    _gutter.Add(label);
                    _lineLabels.Add(label);
                    _labelLines.Add(-1);
                }

                // Slots are handed out by row modulo the pool size, so growing the pool
                // reshuffles every one of them.
                for (var i = 0; i < _labelLines.Count; i++)
                {
                    _labelLines[i] = -1;
                    _lineLabels[i].style.display = DisplayStyle.None;
                }
            }

            int count = _lineLabels.Count;

            // The slots no row on screen maps to are put away.
            for (var i = 0; i < count; i++)
            {
                int row = first + ((i - first % count) % count + count) % count;

                if (row > last && _labelLines[i] != -1)
                {
                    _labelLines[i] = -1;
                    _lineLabels[i].style.display = DisplayStyle.None;
                }
            }

            float scrolled = _scroll.scrollOffset.y;
            int caretLine = _document.GetPosition(_selection.Caret).Line;

            for (int row = first; row <= last; row++)
            {
                int line = _folds.RowToLine(row);
                int slot = row % count;
                Label label = _lineLabels[slot];

                if (_labelLines[slot] != line)
                {
                    _labelLines[slot] = line;
                    label.text = (line + 1).ToString(CultureInfo.InvariantCulture);
                    label.style.display = DisplayStyle.Flex;
                }

                bool marked = _lineSeverity.TryGetValue(line, out DiagnosticSeverity severity);

                label.style.top = GetLineTop(line) - scrolled;
                label.EnableInClassList(LineNumberCurrentClassName, line == caretLine);
                label.EnableInClassList(LineNumberErrorClassName, marked && severity == DiagnosticSeverity.Error);
                label.EnableInClassList(LineNumberWarningClassName, marked && severity == DiagnosticSeverity.Warning);
            }

            int digits = Math.Max(2, _document.LineCount.ToString(CultureInfo.InvariantCulture).Length);

            if (digits != _gutterDigits)
            {
                _gutterDigits = digits;
                _gutter.style.width = digits * _charWidth + GutterPadding + (_showBreakpoints ? BreakpointMargin : 0f) + (_showFolding ? FoldMargin : 0f);
            }
        }

        private void UpdateCurrentLine()
        {
            if (!_bound) return;

            int line = _document.GetPosition(_selection.Caret).Line;

            _currentLine.style.top = GetLineTop(line);
            _currentLine.style.height = _lineHeight;
            _currentLine.EnableInClassList(CurrentLineShownClassName, _selection.IsEmpty);
        }

        private void RequestReveal()
        {
            _revealPending = true;
            _revealAttempts = 0;

            // Showing the caret is the newer wish.
            _scrollRestore = null;
        }

        // Takes up a scroll position that was asked for before there was anything to scroll.
        // The scroll view refuses an offset beyond what it has laid out, so this is tried on
        // each update until the offset sticks, and given up after a while in case the text
        // has since become too short for it.
        private void ApplyScrollRestore()
        {
            Rect viewport = _scroll.contentViewport.layout;

            if (float.IsNaN(viewport.height) || viewport.height <= 0f) return;

            Vector2 wanted = _scrollRestore.Value;

            _scroll.scrollOffset = wanted;

            Vector2 applied = _scroll.scrollOffset;
            bool taken = Math.Abs(applied.x - wanted.x) < 0.5f && Math.Abs(applied.y - wanted.y) < 0.5f;

            if (taken || ++_scrollRestoreAttempts >= MaxScrollRestoreAttempts)
            {
                _scrollRestore = null;
                _scrollRestoreAttempts = 0;
            }
        }

        // Scrolls just far enough to bring the caret on screen. Vertically that needs only the
        // line number. Horizontally it needs the caret's real position, which the field can
        // give only once it has laid the text out, so that half may wait a frame.
        private void ApplyReveal()
        {
            Rect viewport = _scroll.contentViewport.layout;

            if (float.IsNaN(viewport.height) || viewport.height <= 0f) return;

            Vector2 offset = _scroll.scrollOffset;
            int line = _document.GetPosition(_selection.Caret).Line;
            float top = _folds.LineToRow(line) * _lineHeight;
            float bottom = top + _lineHeight;

            if (top < offset.y) offset.y = top;
            else if (bottom > offset.y + viewport.height) offset.y = bottom - viewport.height;

            var settled = true;

            if (!_cursorClamped && _windowValid)
            {
                if (_layoutCurrent)
                {
                    float caret = _textOffset.x + _fieldSelection.cursorPosition.x;
                    float slack = _charWidth * 2f;

                    if (caret - slack < offset.x) offset.x = Math.Max(0f, caret - slack);
                    else if (caret + slack > offset.x + viewport.width) offset.x = caret + slack - viewport.width;
                }
                else
                {
                    settled = false;
                }
            }

            _scroll.scrollOffset = offset;

            // The scroll view refuses an offset beyond its content, and the canvas may not have
            // grown yet for a line that was only just added. A few more tries covers that
            // without holding on to the scroll position for ever.
            Vector2 applied = _scroll.scrollOffset;

            if (Math.Abs(applied.y - offset.y) > 0.5f || Math.Abs(applied.x - offset.x) > 0.5f) settled = false;

            _revealAttempts++;
            _revealPending = !settled && _revealAttempts < MaxRevealAttempts;
        }

        #endregion
    }
}
