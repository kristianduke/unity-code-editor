using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    /// <summary>
    /// An interactive console: what was entered and what it printed above, a prompt below.
    /// Works in Editor panels and in a running game.
    /// </summary>
    /// <remarks>
    /// The console itself knows no language. It shows text, and hands what is typed to an
    /// <see cref="IReplSession"/>: by default the one the language named by
    /// <see cref="LanguageId"/> offers, or one assigned to <see cref="Session"/>. A language
    /// without one still gets a working output pane; <see cref="ShowInput"/> hides the prompt.
    /// <para>
    /// Enter runs the input once it is a whole statement and otherwise starts a new line;
    /// Shift+Enter always starts a new line and Ctrl+Enter always runs. Up and Down on the
    /// first and last line go through earlier inputs. Escape empties the input and Ctrl+L
    /// empties the output.
    /// </para>
    /// <para>
    /// A statement runs on the thread that pressed Enter, and nothing is drawn until it has
    /// finished. What bounds a statement that never finishes is up to the session.
    /// </para>
    /// </remarks>
    [UxmlElement]
    public sealed partial class CodeConsoleElement : VisualElement, IExecutionSink
    {
        #region Fields

        public const string UssClassName = "hb-code-console";
        public const string ScrollClassName = "hb-code-console__scroll";
        public const string EntryClassName = "hb-code-console__entry";
        public const string InputRowClassName = "hb-code-console__input-row";
        public const string InputRowHiddenClassName = "hb-code-console__input-row--hidden";
        public const string PromptClassName = "hb-code-console__prompt";
        public const string InputClassName = "hb-code-console__input";

        private const string StyleSheetPath = "Hitbox.Code/CodeEditor";

        // One label for each run of this many lines: a label re-draws all of its text when a
        // line is added, so short ones keep a long output cheap to add to.
        private const int LinesPerEntry = 40;

        private const int DefaultMaxLines = 2000;
        private const int DefaultMaxInputLines = 12;
        private const int DefaultMaxHistory = 200;
        private const int TabSize = 4;

        private static readonly string[] StreamClassNames =
        {
            "hb-code-console__entry--out",
            "hb-code-console__entry--error",
            "hb-code-console__entry--result",
            "hb-code-console__entry--echo"
        };

        private readonly CodeTheme _theme = new CodeTheme();
        private readonly ScrollView _scroll;
        private readonly VisualElement _transcript;
        private readonly VisualElement _inputRow;
        private readonly Label _prompt;
        private readonly CodeEditorElement _input;

        private readonly List<Entry> _entries = new List<Entry>();
        private readonly List<Entry> _removed = new List<Entry>();
        private readonly List<string> _history = new List<string>();
        private readonly StringBuilder _builder = new StringBuilder();

        private IReplSession _session;
        private FontAsset _fontAsset;

        private int _lineCount;
        private int _maxLines = DefaultMaxLines;
        private int _maxInputLines = DefaultMaxInputLines;
        private int _maxHistory = DefaultMaxHistory;
        private float _fontSize;

        // Where Up and Down are in the history: _history.Count means "not in it", and the
        // text being typed when Up was first pressed waits in _draft.
        private int _historyIndex;
        private string _draft = string.Empty;

        private int _promptLines = -1;
        private string _promptText;
        private bool _swallowNewLine;
        private bool _running;
        private bool _flushQueued;
        private bool _scrollToEnd;

        #endregion

        #region Events

        /// <summary>Raised after an input has been run, with the input and how it ended.</summary>
        public event Action<string, ExecutionResult> Submitted;

        #endregion

        #region Properties

        /// <summary>
        /// The language of the input: decides its colours and indentation, and which
        /// interactive session it is run in unless <see cref="Session"/> is set.
        /// </summary>
        [UxmlAttribute("language")]
        public string LanguageId
        {
            get => _input.LanguageId;
            set
            {
                if (string.Equals(_input.LanguageId, value, StringComparison.Ordinal)) return;

                _input.LanguageId = value;
                _promptLines = -1;
            }
        }

        /// <summary>
        /// The session input is run in. Null, the default, means the one the language offers
        /// for as long as the console is in a panel; taking the console out of its panel ends
        /// that session and its variables. A session assigned here is the caller's to keep
        /// and to dispose.
        /// </summary>
        public IReplSession Session
        {
            get => _session;
            set
            {
                _session = value;
                _promptLines = -1;
            }
        }

        /// <summary>The session input goes to right now, or null when there is none.</summary>
        public IReplSession ActiveSession => _session ?? _input.Session?.GetService<IReplSession>();

        /// <summary>The editor the input is typed in, for settings the console does not repeat.</summary>
        public CodeEditorElement Input => _input;

        /// <summary>Shows the prompt. Turn it off for a pane that only shows output.</summary>
        [UxmlAttribute("show-input")]
        public bool ShowInput
        {
            get => !_inputRow.ClassListContains(InputRowHiddenClassName);
            set => _inputRow.EnableInClassList(InputRowHiddenClassName, !value);
        }

        /// <summary>Uses the light colour set instead of the dark one.</summary>
        [UxmlAttribute("light-theme")]
        public bool LightTheme
        {
            get => ClassListContains(CodeEditorElement.LightClassName);
            set
            {
                EnableInClassList(CodeEditorElement.LightClassName, value);
                _input.LightTheme = value;
            }
        }

        /// <summary>
        /// The size of the text in pixels, or zero to use the stylesheet's
        /// <c>--hb-code-font-size</c>.
        /// </summary>
        [UxmlAttribute("font-size")]
        public float FontSize
        {
            get => _fontSize;
            set
            {
                value = Math.Max(0f, value);

                if (Mathf.Approximately(_fontSize, value)) return;

                _fontSize = value;
                _input.FontSize = value;

                StyleLength size = FontSizeStyle;

                _prompt.style.fontSize = size;

                foreach (Entry entry in _entries)
                {
                    if (entry.Label != null) entry.Label.style.fontSize = size;
                }
            }
        }

        /// <summary>
        /// The most lines of output kept. The oldest are dropped first, a block at a time, so
        /// a script that prints without end cannot use up memory.
        /// </summary>
        [UxmlAttribute("max-lines")]
        public int MaxLines
        {
            get => _maxLines;
            set
            {
                _maxLines = Math.Max(LinesPerEntry, value);

                Trim();
                QueueFlush();
            }
        }

        /// <summary>How many lines the input grows to before it scrolls.</summary>
        [UxmlAttribute("max-input-lines")]
        public int MaxInputLines
        {
            get => _maxInputLines;
            set
            {
                _maxInputLines = Math.Max(1, value);
                _input.FitHeightToLines(1, _maxInputLines);
            }
        }

        /// <summary>The most earlier inputs remembered for Up and Down.</summary>
        public int MaxHistory
        {
            get => _maxHistory;
            set
            {
                _maxHistory = Math.Max(0, value);

                TrimHistory();
            }
        }

        /// <summary>Earlier inputs, oldest first. Save it to bring it back another time.</summary>
        public IReadOnlyList<string> History => _history;

        /// <summary>How many lines of output are being kept.</summary>
        public int LineCount => _lineCount;

        /// <summary>True while an input is being run.</summary>
        public bool IsRunning => _running;

        private StyleLength FontSizeStyle => _fontSize > 0f ? new StyleLength(_fontSize) : new StyleLength(StyleKeyword.Null);

        #endregion

        #region Methods

        /// <summary>
        /// Adds text to the output. Text with line breaks in it is added as that many lines.
        /// </summary>
        public void Write(OutputStream stream, string text)
        {
            if (text == null) return;

            int start = 0;

            while (start <= text.Length)
            {
                int end = text.IndexOf('\n', start);

                if (end < 0) end = text.Length;

                int length = end - start;

                if (length > 0 && text[end - 1] == '\r') length--;

                AppendLine(stream, text, start, length);

                start = end + 1;
            }

            Trim();
            QueueFlush();
        }

        /// <summary>
        /// Writes how a run ended: nothing for one that succeeded, otherwise the traceback, or
        /// the error's name and message when there is no traceback.
        /// </summary>
        public void Report(ExecutionResult result)
        {
            if (result.Succeeded) return;

            if (!string.IsNullOrEmpty(result.Traceback))
            {
                Write(OutputStream.Error, result.Traceback);
                return;
            }

            bool hasType = !string.IsNullOrEmpty(result.ErrorType);
            bool hasMessage = !string.IsNullOrEmpty(result.ErrorMessage);

            // A run that was stopped has a message written for people; the name adds nothing.
            if (result.Cancelled && hasMessage) Write(OutputStream.Error, result.ErrorMessage);
            else if (hasType && hasMessage) Write(OutputStream.Error, result.ErrorType + ": " + result.ErrorMessage);
            else if (hasType || hasMessage) Write(OutputStream.Error, hasType ? result.ErrorType : result.ErrorMessage);
            else Write(OutputStream.Error, "The run failed.");
        }

        /// <summary>Empties the output. The session and the history are left alone.</summary>
        public void ClearOutput()
        {
            foreach (Entry entry in _entries) _removed.Add(entry);

            _entries.Clear();
            _lineCount = 0;

            QueueFlush();
        }

        /// <summary>Everything in the output, as text.</summary>
        public string GetTranscript()
        {
            _builder.Clear();

            foreach (Entry entry in _entries)
            {
                if (_builder.Length > 0) _builder.Append('\n');

                _builder.Append(entry.Text);
            }

            string text = _builder.ToString();

            _builder.Clear();

            return text;
        }

        /// <summary>
        /// Runs <paramref name="source"/> as if it had been typed at the prompt: it is shown
        /// after the prompt, remembered in the history and run in the session.
        /// </summary>
        public ExecutionResult Submit(string source)
        {
            source = CodeDocument.NormalizeLineEndings(source ?? string.Empty).TrimEnd();

            if (_running) return ExecutionResult.Failure("Busy", "An input is already running.");

            IReplSession session = ActiveSession;

            Echo(source, session);

            if (source.Length == 0) return ExecutionResult.Success();

            Remember(source);

            ExecutionResult result;

            if (session == null)
            {
                result = ExecutionResult.Failure("Unavailable", "This language has nothing to run input with.");
            }
            else
            {
                _running = true;

                try
                {
                    result = session.Submit(source, this);
                }
                catch (Exception exception)
                {
                    // A session is expected to report errors, not throw them. One that does
                    // throw must not take the panel's event handling down with it.
                    result = ExecutionResult.Failure(exception.GetType().Name, exception.Message);
                }
                finally
                {
                    _running = false;
                }
            }

            Report(result);

            _scrollToEnd = true;

            Submitted?.Invoke(source, result);

            return result;
        }

        /// <summary>
        /// Starts the session afresh, forgetting its variables, and says so in the output.
        /// </summary>
        public void ResetSession()
        {
            IReplSession session = ActiveSession;

            if (session == null || _running) return;

            session.Reset();

            Write(OutputStream.Echo, "Session reset.");
        }

        /// <summary>
        /// Replaces the remembered inputs, oldest first, as when a saved history is brought back.
        /// </summary>
        public void SetHistory(IEnumerable<string> inputs)
        {
            _history.Clear();

            if (inputs != null)
            {
                foreach (string input in inputs)
                {
                    if (!string.IsNullOrEmpty(input)) _history.Add(input);
                }
            }

            TrimHistory();

            _historyIndex = _history.Count;
            _draft = string.Empty;
        }

        /// <summary>Puts the keyboard focus in the input.</summary>
        public void FocusInput()
        {
            _input.Focus();
        }

        private void AppendLine(OutputStream stream, string text, int start, int length)
        {
            Entry entry = _entries.Count > 0 ? _entries[_entries.Count - 1] : null;

            if (entry == null || entry.Stream != stream || entry.Lines >= LinesPerEntry)
            {
                entry = new Entry(stream);

                _entries.Add(entry);
            }
            else
            {
                entry.Text.Append('\n');
            }

            entry.Text.Append(text, start, length);
            entry.Lines++;
            entry.Dirty = true;

            _lineCount++;
            _scrollToEnd = true;
        }

        private void Trim()
        {
            // Whole blocks go, so the count can dip below the limit by up to one block.
            while (_lineCount > _maxLines && _entries.Count > 1)
            {
                Entry first = _entries[0];

                _entries.RemoveAt(0);
                _removed.Add(first);

                _lineCount -= first.Lines;
            }
        }

        private void QueueFlush()
        {
            if (_flushQueued) return;

            _flushQueued = true;

            // Runs once the console is in a panel, which is also the first time anything
            // could be seen.
            schedule.Execute(Flush);
        }

        // Brings the labels in line with the entries. Done once for however many lines were
        // written since the last frame, not once a line.
        private void Flush()
        {
            _flushQueued = false;

            foreach (Entry entry in _removed) entry.Label?.RemoveFromHierarchy();

            _removed.Clear();

            foreach (Entry entry in _entries)
            {
                if (entry.Label == null)
                {
                    entry.Label = CreateEntryLabel(entry.Stream);

                    _transcript.Add(entry.Label);
                }

                if (!entry.Dirty) continue;

                entry.Dirty = false;
                entry.Label.text = entry.Text.ToString();
            }

            if (_scrollToEnd) ScrollToEndSoon();
        }

        private Label CreateEntryLabel(OutputStream stream)
        {
            var label = new Label
            {
                // Output is shown exactly as it was written: no markup, no escape sequences.
                enableRichText = false,
                parseEscapeSequences = false
            };

            label.selection.isSelectable = true;
            label.AddToClassList(EntryClassName);
            label.AddToClassList(StreamClassNames[Mathf.Clamp((int)stream, 0, StreamClassNames.Length - 1)]);
            label.style.fontSize = FontSizeStyle;

            return label;
        }

        private void ScrollToEndSoon()
        {
            // The new lines have no size until the next layout, so the end is not yet where
            // it will be. Asked for now and again once the content has been laid out.
            ScrollToEnd();

            schedule.Execute(ScrollToEnd);
        }

        private void ScrollToEnd()
        {
            Scroller scroller = _scroll.verticalScroller;

            _scroll.scrollOffset = new Vector2(0f, Math.Max(0f, scroller.highValue));
        }

        private void OnContentResized(GeometryChangedEvent evt)
        {
            if (!_scrollToEnd) return;

            ScrollToEnd();

            // Kept until the height stops changing: text is laid out a frame after it is set.
            if (Mathf.Approximately(evt.oldRect.height, evt.newRect.height)) _scrollToEnd = false;
        }

        private void Echo(string source, IReplSession session)
        {
            string prompt = session?.Prompt ?? string.Empty;
            string continuation = session?.ContinuationPrompt ?? string.Empty;

            _builder.Clear();
            _builder.Append(prompt);

            foreach (char character in source)
            {
                _builder.Append(character);

                if (character == '\n') _builder.Append(continuation);
            }

            string echoed = _builder.ToString();

            _builder.Clear();

            Write(OutputStream.Echo, echoed);
        }

        private void Remember(string source)
        {
            // Running the same thing twice in a row is one entry, as in a shell.
            if (_history.Count == 0 || !string.Equals(_history[_history.Count - 1], source, StringComparison.Ordinal))
            {
                _history.Add(source);

                TrimHistory();
            }

            _historyIndex = _history.Count;
            _draft = string.Empty;
        }

        private void TrimHistory()
        {
            if (_history.Count > _maxHistory) _history.RemoveRange(0, _history.Count - _maxHistory);

            _historyIndex = Math.Min(_historyIndex, _history.Count);
        }

        private void OnKeyDown(KeyDownEvent evt)
        {
            if (!(evt.target is VisualElement target) || !_input.Contains(target)) return;

            KeyCode key = evt.keyCode;
            char character = evt.character;

            // A key press arrives as a key-code event and, for keys that type something, a
            // character event as well. When Enter ran the input, its character must not go
            // on to start a new line in the emptied editor.
            if (key == KeyCode.None)
            {
                if (_swallowNewLine && (character == '\n' || character == '\r')) Swallow(evt);

                _swallowNewLine = false;
                return;
            }

            _swallowNewLine = false;

            // AltGr is reported as Ctrl+Alt and types ordinary characters, so a shortcut is
            // the action key without Alt.
            bool command = evt.actionKey && !evt.altKey;
            bool plain = !command && !evt.shiftKey && !evt.altKey;

            // While the list of completions is up, the arrows and Escape are about the list.
            if (_input.IsCompletionOpen && (key == KeyCode.UpArrow || key == KeyCode.DownArrow || key == KeyCode.Escape)) return;

            switch (key)
            {
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    if (!command && (evt.shiftKey || !IsReadyToRun())) return;

                    _swallowNewLine = true;

                    Swallow(evt);
                    RunInput();
                    return;

                case KeyCode.UpArrow when plain:
                    if (IsCaretOnLine(0) && Recall(-1)) Swallow(evt);
                    return;

                case KeyCode.DownArrow when plain:
                    if (IsCaretOnLine(_input.Document.LineCount - 1) && Recall(1)) Swallow(evt);
                    return;

                case KeyCode.Escape:
                    SetInput(string.Empty);

                    _historyIndex = _history.Count;
                    _draft = string.Empty;

                    Swallow(evt);
                    return;

                case KeyCode.L when command && !evt.shiftKey:
                    ClearOutput();
                    Swallow(evt);
                    return;
            }
        }

        // Enter runs the input when the caret is at its end and the session calls it whole.
        // With the caret further up, Enter is someone editing a block they recalled.
        private bool IsReadyToRun()
        {
            CodeDocument document = _input.Document;
            CodeSelection selection = _input.Selection;

            if (!selection.IsEmpty) return false;

            string text = document.GetText();

            for (int i = selection.Caret; i < text.Length; i++)
            {
                if (!char.IsWhiteSpace(text[i])) return false;
            }

            IReplSession session = ActiveSession;

            return session == null || session.CheckInput(text) != ReplInputState.Incomplete;
        }

        private void RunInput()
        {
            string source = _input.Text;

            _input.HideCompletions();

            SetInput(string.Empty);
            Submit(source);
        }

        private bool IsCaretOnLine(int line)
        {
            CodeSelection selection = _input.Selection;

            return selection.IsEmpty && _input.Document.GetPosition(selection.Caret).Line == line;
        }

        private bool Recall(int step)
        {
            int index = _historyIndex + step;

            if (index < 0 || index > _history.Count) return false;

            if (_historyIndex == _history.Count) _draft = _input.Text;

            _historyIndex = index;

            SetInput(index == _history.Count ? _draft : _history[index]);

            return true;
        }

        private void SetInput(string text)
        {
            _input.Text = text;
            _input.Select(text.Length, text.Length);
        }

        private void Swallow(EventBase evt)
        {
            evt.StopPropagation();

            focusController?.IgnoreEvent(evt);
        }

        // The prompt is one label beside the input, with a line for each line of input: the
        // prompt first, then the continuation prompt.
        private void UpdatePrompt()
        {
            int lines = _input.Document.LineCount;
            IReplSession session = ActiveSession;
            string prompt = session?.Prompt ?? string.Empty;

            if (lines == _promptLines && string.Equals(prompt, _promptText, StringComparison.Ordinal)) return;

            _promptLines = lines;
            _promptText = prompt;

            _builder.Clear();
            _builder.Append(prompt);

            string continuation = session?.ContinuationPrompt ?? string.Empty;

            for (var i = 1; i < lines; i++) _builder.Append('\n').Append(continuation);

            _prompt.text = _builder.ToString();

            _builder.Clear();
        }

        // A click on the empty part of the console is a click on the prompt, as in a terminal.
        // Not one on the output: that is how its text gets selected.
        private void OnBackgroundPointerDown(PointerDownEvent evt)
        {
            if (evt.button != 0 || !ShowInput) return;
            if (evt.target is TextElement || (evt.target is VisualElement target && _input.Contains(target))) return;

            _input.Focus();
        }

        private void OnCustomStyleResolved(CustomStyleResolvedEvent evt)
        {
            _theme.Read(evt.customStyle);

            FontAsset asset = _theme.FontAsset;

            if (asset == null && _theme.Font != null) asset = CodeFonts.Get(_theme.Font, TabSize);
            if (ReferenceEquals(asset, _fontAsset)) return;

            _fontAsset = asset;

            // Set on the scroll view and inherited by the output and the prompt. The input
            // is an editor and sees to its own.
            _scroll.style.unityFontDefinition = asset != null
                ? new StyleFontDefinition(FontDefinition.FromSDFFont(asset))
                : new StyleFontDefinition(StyleKeyword.Null);
        }

        private void OnAttachToPanel(AttachToPanelEvent evt)
        {
            _promptLines = -1;

            if (_entries.Count > 0 || _removed.Count > 0) QueueFlush();
        }

        #endregion

        #region Constructors

        public CodeConsoleElement()
        {
            AddToClassList(UssClassName);

            StyleSheet sheet = Resources.Load<StyleSheet>(StyleSheetPath);

            if (sheet != null) styleSheets.Add(sheet);

            _scroll = new ScrollView(ScrollViewMode.Vertical);
            _scroll.AddToClassList(ScrollClassName);
            _scroll.verticalScroller.slider.focusable = false;

            _transcript = new VisualElement();

            _inputRow = new VisualElement();
            _inputRow.AddToClassList(InputRowClassName);

            _prompt = new Label { enableRichText = false, parseEscapeSequences = false, pickingMode = PickingMode.Ignore };
            _prompt.AddToClassList(PromptClassName);

            // A fitted editor does not grow, which in a row would mean it does not widen
            // either. The holder takes the width and the editor fills it.
            var holder = new VisualElement();
            holder.AddToClassList(InputClassName);

            // Enter at a prompt runs the input. Tab is what takes a completion here.
            _input = new CodeEditorElement { ShowLineNumbers = false, ShowDiagnostics = false, AcceptCompletionWithEnter = false, ShowFolding = false };
            _input.FitHeightToLines(1, _maxInputLines);

            holder.Add(_input);
            _inputRow.Add(_prompt);
            _inputRow.Add(holder);
            _scroll.Add(_transcript);
            _scroll.Add(_inputRow);
            hierarchy.Add(_scroll);

            _scroll.contentContainer.RegisterCallback<GeometryChangedEvent>(OnContentResized);

            RegisterCallback<KeyDownEvent>(OnKeyDown, TrickleDown.TrickleDown);
            RegisterCallback<PointerDownEvent>(OnBackgroundPointerDown);
            RegisterCallback<CustomStyleResolvedEvent>(OnCustomStyleResolved);
            RegisterCallback<AttachToPanelEvent>(OnAttachToPanel);

            // The session, and so the prompt, comes and goes with the input editor's place in
            // a panel; following it on a timer is simpler than following every cause.
            schedule.Execute(UpdatePrompt).Every(50);
        }

        #endregion

        #region Types

        private sealed class Entry
        {
            public readonly OutputStream Stream;
            public readonly StringBuilder Text = new StringBuilder();

            public Label Label;
            public int Lines;
            public bool Dirty;

            public Entry(OutputStream stream)
            {
                Stream = stream;
            }
        }

        #endregion
    }
}
