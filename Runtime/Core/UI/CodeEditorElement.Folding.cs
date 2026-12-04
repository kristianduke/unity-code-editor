using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    // Folding: closing a block so that only its first line is shown. The ranges come from the
    // language's IFoldingProvider; which of them are closed is kept in a LineFolds, which also
    // converts between document lines and the rows they are drawn on.
    public sealed partial class CodeEditorElement
    {
        #region Fields

        public const string FoldingClassName = "hb-code--folding";
        public const string FoldToggleClassName = "hb-code__fold-toggle";
        public const string FoldToggleFoldedClassName = "hb-code__fold-toggle--folded";
        public const string FoldChevronClassName = "hb-code__fold-chevron";
        public const string FoldPlaceholderClassName = "hb-code__fold-placeholder";

        private const float FoldMargin = 14f;
        private const string FoldPlaceholderText = "…";

        private readonly LineFolds _folds = new LineFolds();
        private readonly List<FoldingRange> _foldRanges = new List<FoldingRange>();
        private readonly List<FoldingRange> _foldScratch = new List<FoldingRange>();
        private readonly Dictionary<int, int> _foldEnds = new Dictionary<int, int>();
        private readonly List<VisualElement> _foldToggles = new List<VisualElement>();
        private readonly List<Label> _foldPlaceholders = new List<Label>();
        private readonly List<FoldingRange> _pendingFolds = new List<FoldingRange>();

        private IFoldingProvider _foldingProvider;
        private IndentationFoldingProvider _fallbackFolding;
        private int _fallbackFoldingTabSize;
        private bool _foldRangesDirty = true;
        private bool _showFolding = true;
        private bool _foldsChangedByEdit;

        #endregion

        #region Events

        /// <summary>Raised after a block has been folded or unfolded, by the user or by an edit.</summary>
        public event Action<CodeEditorElement> FoldsChanged;

        #endregion

        #region Properties

        /// <summary>
        /// Whether blocks can be folded: arrows beside the line numbers, and Ctrl+Shift+[ and
        /// Ctrl+Shift+] (Cmd on macOS) at the caret. Turning it off unfolds everything.
        /// </summary>
        [UxmlAttribute("show-folding")]
        public bool ShowFolding
        {
            get => _showFolding;
            set
            {
                if (_showFolding == value) return;

                _showFolding = value;
                _foldRangesDirty = true;

                EnableInClassList(FoldingClassName, value);
                UpdateGutterPicking();

                if (!value) UnfoldAll();

                _gutterDigits = 0;
                _decorDirty = true;
            }
        }

        /// <summary>Every block that can be folded, ordered by the line it starts on.</summary>
        public IReadOnlyList<FoldingRange> FoldingRanges
        {
            get
            {
                EnsureFoldingRanges();

                return _foldRanges;
            }
        }

        /// <summary>The blocks that are folded, ordered by the line each starts on.</summary>
        public IReadOnlyList<FoldingRange> FoldedRanges => _folds.Folded;

        // Lines on screen once the folded ones are taken out.
        private int RowCount => _folds.RowCount(_document.LineCount);

        #endregion

        #region Methods

        /// <summary>True when the block that starts on <paramref name="line"/> is folded.</summary>
        public bool IsFolded(int line)
        {
            return _folds.IsFolded(line);
        }

        /// <summary>True when <paramref name="line"/> is hidden inside a folded block.</summary>
        public bool IsLineHidden(int line)
        {
            return _folds.IsHidden(line);
        }

        /// <summary>
        /// Folds the innermost open block that <paramref name="line"/> starts or lies in.
        /// </summary>
        /// <returns>False when there is no such block.</returns>
        public bool Fold(int line)
        {
            EnsureFoldingRanges();

            FoldingRange best = default;
            var found = false;

            foreach (FoldingRange range in _foldRanges)
            {
                if (range.StartLine > line) break;
                if (range.EndLine < line || _folds.IsFolded(range.StartLine)) continue;

                // Ordered by start, so a later one that still contains the line is further in.
                best = range;
                found = true;
            }

            return found && Fold(best);
        }

        /// <summary>
        /// Folds a block. Any range of two or more lines may be given, such as one remembered
        /// from an earlier session.
        /// </summary>
        public bool Fold(FoldingRange range)
        {
            if (range.EndLine >= _document.LineCount) return false;

            int top = GetTopLine();

            if (!_folds.Fold(range)) return false;

            OnFoldsChanged(top);
            return true;
        }

        /// <summary>Unfolds the block that starts on <paramref name="line"/>, or failing that
        /// the innermost folded block it lies in.</summary>
        /// <returns>False when nothing was folded there.</returns>
        public bool Unfold(int line)
        {
            int top = GetTopLine();
            bool changed = _folds.Unfold(line);

            if (!changed)
            {
                IReadOnlyList<FoldingRange> folded = _folds.Folded;

                for (int i = folded.Count - 1; i >= 0 && !changed; i--)
                {
                    if (folded[i].StartLine <= line && folded[i].EndLine >= line) changed = _folds.Unfold(folded[i].StartLine);
                }
            }

            if (changed) OnFoldsChanged(top);

            return changed;
        }

        /// <summary>Folds the block that starts on <paramref name="line"/>, or unfolds it if it is folded.</summary>
        /// <returns>False when no block starts there.</returns>
        public bool ToggleFold(int line)
        {
            if (_folds.IsFolded(line)) return Unfold(line);

            EnsureFoldingRanges();

            return _foldEnds.TryGetValue(line, out int end) && Fold(new FoldingRange(line, end));
        }

        /// <summary>Folds every block, the ones inside others included.</summary>
        public void FoldAll()
        {
            EnsureFoldingRanges();

            int top = GetTopLine();
            var changed = false;

            foreach (FoldingRange range in _foldRanges) changed |= _folds.Fold(range);

            if (changed) OnFoldsChanged(top);
        }

        /// <summary>Unfolds everything.</summary>
        public void UnfoldAll()
        {
            int top = GetTopLine();

            if (_folds.Clear()) OnFoldsChanged(top);
        }

        /// <summary>
        /// Folds again the blocks that were folded before, such as <see cref="FoldedRanges"/>
        /// remembered with a file. A range that is no longer a block (the file was changed
        /// elsewhere) is skipped. May be called before the editor is in a panel; the folds are
        /// then put back once its language is known. Leaves the scroll position alone, so
        /// set <see cref="ScrollOffset"/> afterwards.
        /// </summary>
        public void RestoreFolds(IEnumerable<FoldingRange> ranges)
        {
            _pendingFolds.Clear();

            if (ranges != null) _pendingFolds.AddRange(ranges);

            if (_bound) ApplyPendingFolds();
        }

        private void ApplyPendingFolds()
        {
            if (_pendingFolds.Count == 0) return;

            EnsureFoldingRanges();

            var changed = false;

            foreach (FoldingRange range in _pendingFolds)
            {
                if (_foldEnds.TryGetValue(range.StartLine, out int end) && end == range.EndLine) changed |= _folds.Fold(range);
            }

            _pendingFolds.Clear();

            if (changed) OnFoldsChanged(-1);
        }

        private void UpdateGutterPicking()
        {
            _gutter.pickingMode = _showBreakpoints || _showFolding ? PickingMode.Position : PickingMode.Ignore;
        }

        // A new document: nothing is folded, and folds meant for the old one are dropped.
        private void ResetFolding()
        {
            _folds.Clear();
            _pendingFolds.Clear();
            _foldRangesDirty = true;
            _indentGuidesDirty = true;
        }

        private void EnsureFoldingRanges()
        {
            if (!_foldRangesDirty) return;

            _foldRangesDirty = false;
            _foldRanges.Clear();
            _foldEnds.Clear();

            if (!_bound || !_showFolding) return;

            IFoldingProvider provider = _foldingProvider;

            if (provider == null)
            {
                if (_fallbackFolding == null || _fallbackFoldingTabSize != _indentOptions.TabSize)
                {
                    _fallbackFoldingTabSize = _indentOptions.TabSize;
                    _fallbackFolding = new IndentationFoldingProvider(_fallbackFoldingTabSize);
                }

                provider = _fallbackFolding;
            }

            _foldScratch.Clear();

            try
            {
                provider.GetFoldingRanges(_document, _tokens, _foldScratch);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }

            int lines = _document.LineCount;

            // One range per first line, the widest, which is the one a click there should fold.
            foreach (FoldingRange range in _foldScratch)
            {
                if (range.StartLine < 0 || range.EndLine <= range.StartLine || range.EndLine >= lines) continue;

                if (!_foldEnds.TryGetValue(range.StartLine, out int end) || range.EndLine > end) _foldEnds[range.StartLine] = range.EndLine;
            }

            foreach (KeyValuePair<int, int> pair in _foldEnds) _foldRanges.Add(new FoldingRange(pair.Key, pair.Value));

            _foldRanges.Sort((a, b) => a.StartLine.CompareTo(b.StartLine));
        }

        // Moves folds along with an edit, before anything else hears of it. Must run before
        // TrackBreakpoints, which takes the new line count as the one to compare against.
        private void TrackFolds(TextChange change)
        {
            _foldRangesDirty = true;

            if (_folds.IsEmpty) return;

            int before = _trackedLineCount;
            int count = _document.LineCount;
            bool changed;

            if (before < 0)
            {
                changed = _folds.Clear();
            }
            else
            {
                int delta = count - before;
                string inserted = change.NewText ?? string.Empty;
                int insertedBreaks = 0;

                foreach (char c in inserted)
                {
                    if (c == '\n') insertedBreaks++;
                }

                int startLine = _document.GetPosition(Math.Min(change.Start, _document.Length)).Line;
                int oldEndLine = startLine + (insertedBreaks - delta);

                // New whole lines typed in front of a folded line push it down unchanged.
                bool atLineStart = change.OldLength == 0 && inserted.EndsWith("\n", StringComparison.Ordinal)
                    && change.Start == _document.GetLineSpan(startLine).Start;

                changed = _folds.Track(startLine, oldEndLine, delta, atLineStart);
            }

            if (!changed) return;

            _foldsChangedByEdit = true;
            _decorDirty = true;

            FoldsChanged?.Invoke(this);
        }

        // After folds open or close: the caret is moved out of anything now hidden, the field
        // is refilled, and the line that was at the top of the screen is kept there.
        private void OnFoldsChanged(int topLine)
        {
            _decorDirty = true;

            if (_bound)
            {
                int caretLine = _document.GetPosition(_selection.Caret).Line;
                int anchorLine = _document.GetPosition(_selection.Anchor).Line;

                if (_folds.IsHidden(caretLine) || _folds.IsHidden(anchorLine))
                {
                    int header = _folds.RowToLine(_folds.LineToRow(caretLine));

                    _selection = CodeSelection.At(_document.GetLineSpan(header).End);
                    SelectionChanged?.Invoke(this);
                }

                UpdateCanvasSize();
                PlanWindow(true);

                if (topLine >= 0)
                {
                    float wanted = _folds.LineToRow(topLine) * _lineHeight;

                    if (Math.Abs(wanted - _scroll.scrollOffset.y) > 0.5f) ScrollOffset = new Vector2(_scroll.scrollOffset.x, wanted);
                }
            }

            FoldsChanged?.Invoke(this);
        }

        // Opens whatever hides the line, so that the caret or a debugger can be shown on it.
        private void RevealFoldsAt(int line)
        {
            if (!_folds.IsHidden(line)) return;

            int top = GetTopLine();

            _folds.Reveal(line);
            OnFoldsChanged(top);
        }

        private int GetTopLine()
        {
            if (!_bound) return -1;

            int row = (int)Math.Floor(_scroll.scrollOffset.y / _lineHeight);

            return _folds.RowToLine(Math.Max(0, Math.Min(row, RowCount - 1)));
        }

        // Moves the caret by rows rather than lines, so that up and down step over folds.
        private int MoveVertically(int caret, int rows)
        {
            if (_folds.IsEmpty) return CaretNavigation.Vertical(_document, caret, rows, ref _preferredColumn);

            int line = _document.GetPosition(caret).Line;
            int row = _folds.LineToRow(line);
            int target = Math.Max(0, Math.Min(row + rows, RowCount - 1));
            int targetLine = _folds.RowToLine(target);

            if (targetLine != line) return CaretNavigation.Vertical(_document, caret, targetLine - line, ref _preferredColumn);

            // Already on the first or last row: to the start or end of it, as at the ends of a file.
            return rows < 0 ? _document.GetLineSpan(line).Start : _document.GetLineSpan(line).End;
        }

        private void OnFoldShortcut(bool fold)
        {
            if (!_showFolding) return;

            int line = _document.GetPosition(_selection.Caret).Line;

            if (fold) Fold(line);
            else Unfold(line);
        }

        // A click in the folding strip on the gutter's right edge, on a line a block starts on.
        private bool TryFoldFromGutter(PointerDownEvent evt, int line)
        {
            if (!_showFolding) return false;

            float width = _gutter.layout.width;

            if (float.IsNaN(width) || evt.localPosition.x < width - FoldMargin - 2f) return false;

            EnsureFoldingRanges();

            return (_foldEnds.ContainsKey(line) || _folds.IsFolded(line)) && ToggleFold(line);
        }

        // The arrows beside the line numbers, and the "…" after each folded line.
        private void UpdateFoldMarks()
        {
            var toggles = 0;
            var placeholders = 0;

            if (_bound && _showFolding)
            {
                EnsureFoldingRanges();
                GetVisibleRows(out int firstRow, out int lastRow);

                float scrolled = _scroll.scrollOffset.y;

                for (int row = firstRow; row <= lastRow; row++)
                {
                    int line = _folds.RowToLine(row);
                    bool folded = _folds.IsFolded(line);

                    if (!folded && !_foldEnds.ContainsKey(line)) continue;

                    if (_showLineNumbers)
                    {
                        VisualElement toggle = GetFoldToggle(toggles++);

                        toggle.style.display = DisplayStyle.Flex;
                        toggle.EnableInClassList(FoldToggleFoldedClassName, folded);
                        PlaceInGutter(toggle, line, scrolled);
                    }

                    if (folded)
                    {
                        Label placeholder = GetFoldPlaceholder(placeholders++);

                        placeholder.userData = line;
                        placeholder.style.display = DisplayStyle.Flex;
                        placeholder.style.left = GetOffsetX(_document.GetLineSpan(line).End) + _charWidth * 0.5f;
                        placeholder.style.top = GetLineTop(line) + 1f;
                        placeholder.style.height = Math.Max(1f, _lineHeight - 2f);
                    }
                }
            }

            for (int i = toggles; i < _foldToggles.Count; i++) _foldToggles[i].style.display = DisplayStyle.None;
            for (int i = placeholders; i < _foldPlaceholders.Count; i++) _foldPlaceholders[i].style.display = DisplayStyle.None;
        }

        private VisualElement GetFoldToggle(int index)
        {
            if (index < _foldToggles.Count) return _foldToggles[index];

            var toggle = new VisualElement { pickingMode = PickingMode.Ignore };
            var chevron = new VisualElement { pickingMode = PickingMode.Ignore };

            toggle.AddToClassList(FoldToggleClassName);
            chevron.AddToClassList(FoldChevronClassName);
            toggle.Add(chevron);

            _gutter.Add(toggle);
            _foldToggles.Add(toggle);

            return toggle;
        }

        private Label GetFoldPlaceholder(int index)
        {
            if (index < _foldPlaceholders.Count) return _foldPlaceholders[index];

            var placeholder = new Label(FoldPlaceholderText) { enableRichText = false };

            placeholder.AddToClassList(FoldPlaceholderClassName);
            placeholder.style.fontSize = FontSizeStyle;
            placeholder.RegisterCallback<PointerDownEvent>(OnFoldPlaceholderPointerDown);

            // Over the text and its underlines, so that it takes the click.
            _canvas.Add(placeholder);
            _foldPlaceholders.Add(placeholder);

            return placeholder;
        }

        private void OnFoldPlaceholderPointerDown(PointerDownEvent evt)
        {
            if (evt.button != 0 || !(evt.currentTarget is Label label) || !(label.userData is int line)) return;

            Unfold(line);
            evt.StopPropagation();
        }

        #endregion
    }
}
