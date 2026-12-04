using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    // What is wrong with the text: running the language's checks, underlining what they find,
    // marking the line numbers, and showing the message when the pointer rests on an underline.
    public sealed partial class CodeEditorElement
    {
        #region Fields

        public const string LineNumberErrorClassName = "hb-code__line-number--error";
        public const string LineNumberWarningClassName = "hb-code__line-number--warning";

        private const long HoverDelayMs = 400;
        private const int MaxLinesPerDiagnostic = 400;

        private readonly Dictionary<int, DiagnosticSeverity> _lineSeverity = new Dictionary<int, DiagnosticSeverity>();
        private readonly List<int> _hoverDiagnostics = new List<int>();

        private AnalysisScheduler _analysis;
        private bool _showDiagnostics = true;

        private CodePopup _hover;
        private IVisualElementScheduledItem _hoverTimer;
        private int _hoverMark = -1;
        private Vector2 _hoverPoint;

        #endregion

        #region Events

        /// <summary>Raised when <see cref="Diagnostics"/> has changed.</summary>
        public event Action<CodeEditorElement> DiagnosticsChanged;

        #endregion

        #region Properties

        /// <summary>
        /// Everything the language's checks currently report, in document order, with spans as
        /// offsets into the document as it is now. Empty while the editor is not in a panel.
        /// </summary>
        public IReadOnlyList<CodeDiagnostic> Diagnostics => _analysis != null ? _analysis.Diagnostics : Array.Empty<CodeDiagnostic>();

        /// <summary>
        /// Whether the text is checked and mistakes underlined. Turn it off for text that is
        /// not meant to be a whole program, such as one line of input.
        /// </summary>
        [UxmlAttribute("show-diagnostics")]
        public bool ShowDiagnostics
        {
            get => _showDiagnostics;
            set
            {
                if (_showDiagnostics == value) return;

                _showDiagnostics = value;

                if (!_bound) return;

                CreateAnalysis();
                OnDiagnosticsChanged(_analysis);
            }
        }

        internal AnalysisScheduler Analysis => _analysis;

        internal DiagnosticLayer DiagnosticMarks => _marks;

        #endregion

        #region Methods

        private void CreateAnalysis()
        {
            DisposeAnalysis();

            if (!_showDiagnostics || _session == null) return;

            _analysis = new AnalysisScheduler(_document, _session, _source?.PersistentKey);
            _analysis.DiagnosticsChanged += OnDiagnosticsChanged;
        }

        private void DisposeAnalysis()
        {
            ClearHover();

            if (_analysis == null) return;

            _analysis.DiagnosticsChanged -= OnDiagnosticsChanged;
            _analysis.Dispose();
            _analysis = null;
        }

        private void OnDiagnosticsChanged(AnalysisScheduler scheduler)
        {
            _decorDirty = true;

            DiagnosticsChanged?.Invoke(this);
        }

        // Works out where the underlines for the lines on screen go, and which line numbers
        // to mark. Called when the diagnostics change, when the view scrolls, and each time
        // the field has laid its text out afresh.
        private void UpdateDiagnosticMarks()
        {
            _marks.Begin();
            _lineSeverity.Clear();

            IReadOnlyList<CodeDiagnostic> diagnostics = Diagnostics;

            if (_bound && diagnostics.Count > 0)
            {
                GetVisibleLines(out int first, out int last);

                int from = _document.GetLineSpan(first).Start;
                int to = _document.GetLineSpan(last).End;

                for (var i = 0; i < diagnostics.Count; i++)
                {
                    TextSpan span = diagnostics[i].Span;

                    // The list is in order of where each starts.
                    if (span.Start > to) break;
                    if (span.End < from) continue;

                    DiagnosticSeverity severity = diagnostics[i].Severity;
                    int startLine = _document.GetPosition(span.Start).Line;
                    int endLine = span.IsEmpty ? startLine : _document.GetPosition(span.End).Line;

                    // The line number is marked where the trouble starts, once; inside a fold,
                    // on the line the fold is under.
                    int markLine = _folds.IsHidden(startLine) ? _folds.RowToLine(_folds.LineToRow(startLine)) : startLine;

                    if (markLine >= first && (!_lineSeverity.TryGetValue(markLine, out DiagnosticSeverity marked) || severity > marked))
                    {
                        _lineSeverity[markLine] = severity;
                    }

                    int lineFrom = Math.Max(startLine, first);
                    int lineTo = Math.Min(Math.Min(endLine, last), lineFrom + MaxLinesPerDiagnostic);

                    for (int line = lineFrom; line <= lineTo; line++)
                    {
                        // Nothing is drawn for folded-away lines; the line number of the
                        // folded line still shows the worst of what is in it.
                        if (_folds.IsHidden(line)) continue;

                        TextSpan lineSpan = _document.GetLineSpan(line);
                        int start = Math.Max(span.Start, lineSpan.Start);
                        int end = Math.Min(span.End, lineSpan.End);

                        // Blank lines in the middle of a long span get nothing; the line it
                        // starts on always gets something to see and to point at.
                        if (end <= start && line != startLine) continue;

                        float left = GetOffsetX(start);
                        float right = end > start ? GetOffsetX(end) : left;

                        if (right - left < _charWidth) right = left + _charWidth;

                        _marks.Add(new DiagnosticLayer.Mark(left, right, GetLineTop(line), _lineHeight, severity, i));
                    }
                }
            }

            // The pointer may now be resting on something else entirely.
            if (_marks.End()) ClearHover();
        }

        private void OnPointerMove(PointerMoveEvent evt)
        {
            if (!_bound || _marks.MarkCount == 0 || evt.pressedButtons != 0 || !_scroll.contentViewport.worldBound.Contains(evt.position))
            {
                ClearHover();
                return;
            }

            Vector2 point = _canvas.WorldToLocal(evt.position);
            int mark = _marks.Find(point);

            if (mark < 0)
            {
                ClearHover();
                return;
            }

            _hoverPoint = point;

            if (mark == _hoverMark) return;

            ClearHover();

            _hoverMark = mark;

            if (_hoverTimer == null) _hoverTimer = schedule.Execute(ShowHover);

            _hoverTimer.ExecuteLater(HoverDelayMs);
        }

        private void OnPointerLeave(PointerLeaveEvent evt)
        {
            ClearHover();
        }

        private void ShowHover()
        {
            if (!_bound || _hoverMark < 0 || _hoverMark >= _marks.MarkCount) return;

            IReadOnlyList<CodeDiagnostic> diagnostics = Diagnostics;

            // Several diagnostics can sit on the same characters; all of them are listed.
            _hoverDiagnostics.Clear();

            for (int mark = _marks.Find(_hoverPoint); mark >= 0; mark = _marks.Find(_hoverPoint, mark + 1))
            {
                int index = _marks.GetMark(mark).Diagnostic;

                if (index < diagnostics.Count && !_hoverDiagnostics.Contains(index)) _hoverDiagnostics.Add(index);
            }

            if (_hoverDiagnostics.Count == 0) return;

            _hover ??= new CodePopup();
            _hover.Clear();

            for (var i = 0; i < _hoverDiagnostics.Count; i++)
            {
                CodeDiagnostic diagnostic = diagnostics[_hoverDiagnostics[i]];

                // Plain text: a message is free to mention List<T>.
                var label = new Label(string.IsNullOrEmpty(diagnostic.Code) ? diagnostic.Message : diagnostic.Message + "  (" + diagnostic.Code + ")")
                {
                    enableRichText = false,
                    pickingMode = PickingMode.Ignore
                };

                label.AddToClassList(CodePopup.MessageClassName);
                label.AddToClassList(CodePopup.MessageClassName + "--" + diagnostic.Severity.ToString().ToLowerInvariant());

                _hover.Add(label);
            }

            DiagnosticLayer.Mark under = _marks.GetMark(_hoverMark);

            _hover.Show(this, _canvas.LocalToWorld(new Rect(under.Left, under.Top, under.Right - under.Left, under.Height)));
        }

        private void ClearHover()
        {
            _hoverMark = -1;
            _hoverTimer?.Pause();

            if (_hover != null && _hover.IsShown) _hover.Hide();
        }

        #endregion
    }
}
