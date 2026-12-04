using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    // Breakpoints in the gutter, the line a debugged script is on, and following an
    // IDebugSession. The editor knows nothing about any one language here: a language that can
    // debug offers an IDebuggableExecutor, and its sessions report lines.
    public sealed partial class CodeEditorElement
    {
        #region Fields

        public const string GutterBreakpointsClassName = "hb-code__gutter--breakpoints";
        public const string BreakpointClassName = "hb-code__breakpoint";
        public const string ExecutionLineClassName = "hb-code__execution-line";
        public const string ExecutionLinePausedClassName = "hb-code__execution-line--paused";
        public const string ExecutionMarkerClassName = "hb-code__execution-marker";
        public const string ExecutionMarkerPausedClassName = "hb-code__execution-marker--paused";

        private const float BreakpointMargin = 16f;
        private const float MaxDebugStep = 0.25f;

        private readonly SortedSet<int> _breakpoints = new SortedSet<int>();
        private readonly List<VisualElement> _breakpointMarks = new List<VisualElement>();
        private readonly List<int> _shifted = new List<int>();

        private VisualElement _executionLineElement;
        private VisualElement _executionMarker;
        private bool _showBreakpoints;
        private int _executionLine = -1;
        private bool _executionPaused;
        private int _trackedLineCount = -1;

        private IDebugSession _debugSession;
        private bool _driveDebugSession = true;
        private float _lastDebugTime = -1f;

        #endregion

        #region Events

        /// <summary>Raised when a breakpoint is added or removed, by the user or by code.</summary>
        public event Action<CodeEditorElement> BreakpointsChanged;

        #endregion

        #region Properties

        /// <summary>
        /// Whether clicking the gutter sets breakpoints, and the gutter has room for them. The
        /// gutter is the column of line numbers, so this needs <see cref="ShowLineNumbers"/>.
        /// </summary>
        [UxmlAttribute("show-breakpoints")]
        public bool ShowBreakpoints
        {
            get => _showBreakpoints;
            set
            {
                if (_showBreakpoints == value) return;

                _showBreakpoints = value;
                UpdateGutterPicking();
                _gutter.EnableInClassList(GutterBreakpointsClassName, value);

                // The gutter is widened for the breakpoints the next time it is laid out.
                _gutterDigits = 0;
                _decorDirty = true;
            }
        }

        /// <summary>Zero-based lines with a breakpoint, lowest first.</summary>
        public IReadOnlyCollection<int> Breakpoints => _breakpoints;

        /// <summary>
        /// Zero-based line a script is on, highlighted with an arrow in the gutter, or -1 for
        /// none. Set by <see cref="DebugSession"/>, or by hand for a script run some other way.
        /// </summary>
        public int ExecutionLine
        {
            get => _executionLine;
            set
            {
                value = Math.Max(-1, value);

                if (_executionLine == value) return;

                _executionLine = value;
                _decorDirty = true;
            }
        }

        /// <summary>
        /// Whether the script at <see cref="ExecutionLine"/> is stopped there (a breakpoint or a
        /// step) rather than running through it. The two are drawn differently.
        /// </summary>
        public bool ExecutionPaused
        {
            get => _executionPaused;
            set
            {
                if (_executionPaused == value) return;

                _executionPaused = value;
                _decorDirty = true;
            }
        }

        /// <summary>
        /// A debug run to follow: the editor shows its line, sends it the breakpoints, and while
        /// <see cref="DriveDebugSession"/> is set calls its <see cref="IDebugSession.Update"/>
        /// as it ticks. The editor never disposes it. Null to stop following.
        /// </summary>
        public IDebugSession DebugSession
        {
            get => _debugSession;
            set
            {
                if (ReferenceEquals(_debugSession, value)) return;

                if (_debugSession != null) _debugSession.Changed -= OnDebugSessionChanged;

                _debugSession = value;
                _lastDebugTime = -1f;

                if (_debugSession != null)
                {
                    _debugSession.Changed += OnDebugSessionChanged;
                    _debugSession.SetBreakpoints(_breakpoints);
                }

                OnDebugSessionChanged(_debugSession);
            }
        }

        /// <summary>
        /// Whether the editor runs <see cref="DebugSession"/> as it ticks, in real time. Turn it
        /// off when a game drives the script itself, with its own clock.
        /// </summary>
        public bool DriveDebugSession
        {
            get => _driveDebugSession;
            set
            {
                _driveDebugSession = value;
                _lastDebugTime = -1f;
            }
        }

        #endregion

        #region Methods

        /// <summary>Adds a breakpoint to a line that has none, or removes the one it has.</summary>
        /// <param name="line">Zero-based line.</param>
        /// <returns>True when the line now has a breakpoint.</returns>
        public bool ToggleBreakpoint(int line)
        {
            if (line < 0) return false;

            bool added = _breakpoints.Add(line);

            if (!added) _breakpoints.Remove(line);

            OnBreakpointsChanged();
            return added;
        }

        /// <summary>Replaces every breakpoint. Zero-based lines.</summary>
        public void SetBreakpoints(IEnumerable<int> lines)
        {
            _breakpoints.Clear();

            if (lines != null)
            {
                foreach (int line in lines)
                {
                    if (line >= 0) _breakpoints.Add(line);
                }
            }

            OnBreakpointsChanged();
        }

        /// <summary>Scrolls so that a line is on screen, without moving the caret.</summary>
        /// <param name="line">Zero-based line.</param>
        public void RevealLine(int line)
        {
            Rect viewport = _scroll.contentViewport.layout;

            if (line < 0) return;

            if (_bound && line < _document.LineCount) RevealFoldsAt(line);

            if (float.IsNaN(viewport.height) || viewport.height <= 0f) return;

            Vector2 offset = _scroll.scrollOffset;
            float top = _folds.LineToRow(line) * _lineHeight;
            float bottom = top + _lineHeight;

            // A line brought into view lands a few lines in from the edge, with some context.
            float context = Math.Min(3f * _lineHeight, viewport.height / 3f);

            if (top < offset.y) offset.y = Math.Max(0f, top - context);
            else if (bottom > offset.y + viewport.height) offset.y = bottom - viewport.height + context;
            else return;

            ScrollOffset = offset;
        }

        private void CreateDebugDecorations()
        {
            _executionLineElement = new VisualElement { pickingMode = PickingMode.Ignore };
            _executionLineElement.AddToClassList(ExecutionLineClassName);
            _executionLineElement.style.display = DisplayStyle.None;

            _executionMarker = new VisualElement { pickingMode = PickingMode.Ignore };
            _executionMarker.AddToClassList(ExecutionMarkerClassName);
            _executionMarker.style.display = DisplayStyle.None;

            // Behind the text, over the current-line band.
            _canvas.Insert(_canvas.IndexOf(_currentLine) + 1, _executionLineElement);
            _gutter.Add(_executionMarker);

            _gutter.RegisterCallback<PointerDownEvent>(OnGutterPointerDown);
        }

        private void OnGutterPointerDown(PointerDownEvent evt)
        {
            if (!_bound || evt.button != 0) return;

            float y = evt.localPosition.y + _scroll.scrollOffset.y;
            int row = Mathf.Clamp(Mathf.FloorToInt(y / _lineHeight), 0, RowCount - 1);
            int line = _folds.RowToLine(row);

            // The folding arrows have the strip on the right; breakpoints the rest.
            if (TryFoldFromGutter(evt, line))
            {
                evt.StopPropagation();
                return;
            }

            if (!_showBreakpoints) return;

            ToggleBreakpoint(line);
            evt.StopPropagation();
        }

        private void OnBreakpointsChanged()
        {
            _decorDirty = true;
            _debugSession?.SetBreakpoints(_breakpoints);

            BreakpointsChanged?.Invoke(this);
        }

        private void OnDebugSessionChanged(IDebugSession session)
        {
            if (session == null || session.State == DebugState.Ended)
            {
                ExecutionLine = -1;
                ExecutionPaused = false;
                return;
            }

            bool paused = session.State == DebugState.Paused;
            int line = session.CurrentLine;

            ExecutionPaused = paused;
            ExecutionLine = line;

            if (paused && line >= 0) RevealLine(line);
        }

        // Runs the followed session for the time since the last tick. A long gap (the window
        // was hidden, the Editor was busy) counts as one short step, so a script set to a few
        // lines a second does not race through a backlog.
        private void DriveDebug()
        {
            if (_debugSession == null || !_driveDebugSession || _debugSession.State != DebugState.Running) return;

            float now = Time.realtimeSinceStartup;
            float step = _lastDebugTime < 0f ? 0f : Math.Min(now - _lastDebugTime, MaxDebugStep);

            _lastDebugTime = now;

            try
            {
                _debugSession.Update(step);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                _debugSession.Stop();
            }
        }

        // Keeps breakpoints on the lines they were set on as lines are added or removed above
        // them. A breakpoint on a line that is joined to the one above moves up with it.
        private void TrackBreakpoints(TextChange change)
        {
            int count = _document.LineCount;
            int before = _trackedLineCount;

            _trackedLineCount = count;

            if (before < 0 || count == before || _breakpoints.Count == 0) return;

            int delta = count - before;
            int startLine = _document.GetPosition(Math.Min(change.Start, _document.Length)).Line;

            // A line break typed at the very start of a line pushes that line itself down.
            bool atLineStart = change.OldLength == 0 && delta > 0 && change.Start == _document.GetLineSpan(startLine).Start;
            int firstMoved = atLineStart ? startLine : startLine + 1;

            _shifted.Clear();

            foreach (int line in _breakpoints)
            {
                if (line < firstMoved)
                {
                    _shifted.Add(line);
                }
                else if (delta < 0 && line <= startLine - delta)
                {
                    // On a line that was removed: kept on the line it was joined to.
                    _shifted.Add(startLine);
                }
                else
                {
                    _shifted.Add(line + delta);
                }
            }

            _breakpoints.Clear();

            foreach (int line in _shifted)
            {
                if (line >= 0 && line < count) _breakpoints.Add(line);
            }

            OnBreakpointsChanged();
        }

        private void UpdateDebugDecorations()
        {
            if (!_bound) return;

            float scrolled = _scroll.scrollOffset.y;
            GetVisibleLines(out int first, out int last);

            // The highlighted line.
            bool showLine = _executionLine >= 0 && _executionLine < _document.LineCount;

            _executionLineElement.style.display = showLine ? DisplayStyle.Flex : DisplayStyle.None;
            _executionLineElement.EnableInClassList(ExecutionLinePausedClassName, _executionPaused);

            if (showLine)
            {
                _executionLineElement.style.top = GetLineTop(_executionLine);
                _executionLineElement.style.height = _lineHeight;
            }

            bool showMarker = showLine && _showLineNumbers && _executionLine >= first && _executionLine <= last;

            _executionMarker.style.display = showMarker ? DisplayStyle.Flex : DisplayStyle.None;
            _executionMarker.EnableInClassList(ExecutionMarkerPausedClassName, _executionPaused);

            if (showMarker) PlaceInGutter(_executionMarker, _executionLine, scrolled);

            // One dot per breakpoint on screen, from a pool that only grows.
            var used = 0;

            if (_showBreakpoints && _showLineNumbers)
            {
                foreach (int line in _breakpoints.GetViewBetween(first, last))
                {
                    if (_folds.IsHidden(line)) continue;

                    if (used == _breakpointMarks.Count)
                    {
                        var mark = new VisualElement { pickingMode = PickingMode.Ignore };

                        mark.AddToClassList(BreakpointClassName);

                        // Under the execution arrow, which is drawn over a breakpoint it stops at.
                        _gutter.Insert(_gutter.IndexOf(_executionMarker), mark);
                        _breakpointMarks.Add(mark);
                    }

                    VisualElement dot = _breakpointMarks[used++];

                    dot.style.display = DisplayStyle.Flex;
                    PlaceInGutter(dot, line, scrolled);
                }
            }

            for (int i = used; i < _breakpointMarks.Count; i++) _breakpointMarks[i].style.display = DisplayStyle.None;
        }

        // Centres a gutter mark on a line. Its size comes from the stylesheet.
        private void PlaceInGutter(VisualElement mark, int line, float scrolled)
        {
            float size = mark.resolvedStyle.height;

            if (float.IsNaN(size) || size <= 0f) size = 10f;

            mark.style.top = GetLineTop(line) - scrolled + (_lineHeight - size) * 0.5f;
        }

        #endregion
    }
}
