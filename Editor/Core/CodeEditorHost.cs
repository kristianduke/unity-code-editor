using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code.Editor
{
    /// <summary>
    /// A code editor together with what it needs to edit a stored document inside the Unity
    /// Editor: a bar with the name, Save and Revert, a count of problems, and a warning when
    /// the file has been changed by another program. For a language that can run code it
    /// also has a Run button and a console underneath.
    /// </summary>
    /// <remarks>
    /// This is what the Code Editor window and the asset Inspectors are made of; use it to put
    /// the same thing in a window of your own. Give it a <see cref="Source"/> and add it to a
    /// panel. While it is in a panel it holds the source's shared <see cref="CodeBuffer"/>, so
    /// two hosts showing one file show the same edits; when it leaves, unsaved edits stay in
    /// the session store until the file is shown again.
    /// </remarks>
    public sealed class CodeEditorHost : VisualElement
    {
        #region Fields

        public const string UssClassName = "hb-code-host";
        public const string ToolbarClassName = "hb-code-host__toolbar";
        public const string NameClassName = "hb-code-host__name";
        public const string NoteClassName = "hb-code-host__note";
        public const string ProblemsClassName = "hb-code-host__problems";
        public const string ProblemsErrorClassName = "hb-code-host__problems--error";
        public const string BannerClassName = "hb-code-host__banner";
        public const string BannerShownClassName = "hb-code-host__banner--shown";
        public const string BannerTextClassName = "hb-code-host__banner-text";
        public const string SplitterClassName = "hb-code-host__splitter";
        public const string ConsolePaneClassName = "hb-code-host__console";
        public const string ConsolePaneShownClassName = "hb-code-host__console--shown";

        private const string StyleSheetPath = "Packages/com.hitbox.code/Editor/Core/CodeEditorHost.uss";
        private const string DirtyMark = " •";

        // What is always left for the text when the console is dragged taller.
        private const float MinEditorHeight = 60f;

        private readonly Toolbar _toolbar;
        private readonly Label _name;
        private readonly Label _note;
        private readonly ToolbarButton _problems;
        private readonly Label _language;
        private readonly ToolbarButton _run;
        private readonly ToolbarToggle _consoleToggle;
        private readonly ToolbarButton _revert;
        private readonly ToolbarButton _save;
        private readonly VisualElement _banner;
        private readonly Label _bannerText;
        private readonly Button _keep;
        private readonly Button _reload;
        private readonly CodeEditorElement _editor;
        private readonly VisualElement _splitter;
        private readonly VisualElement _consolePane;
        private readonly ToolbarButton _resetConsole;
        private readonly CodeConsoleElement _console;

        private ICodeDocumentSource _source;
        private CodeBuffer _buffer;
        private LinePosition _caret;
        private int _pendingLine = -1;
        private string _notice;
        private bool _inspectorSized;
        private bool _canRun;
        private bool _hasConsole;
        private string _historyLanguage;
        private int _dragPointer = -1;
        private float _dragStartY;
        private float _dragStartHeight;

        #endregion

        #region Events

        /// <summary>
        /// Raised when something a title or a prompt might show has changed: the buffer, its
        /// unsaved state, or its name.
        /// </summary>
        public event Action<CodeEditorHost> StateChanged;

        #endregion

        #region Properties

        /// <summary>The editor element inside.</summary>
        public CodeEditorElement Editor => _editor;

        /// <summary>
        /// The console under the editor. It is there for every language, but only shown, and
        /// only given a prompt, for one that can run code.
        /// </summary>
        public CodeConsoleElement Console => _console;

        /// <summary>True when the language of the document being edited can run a script.</summary>
        public bool CanRun => _canRun;

        /// <summary>The buffer being edited. Null while the host is not in a panel or has no source.</summary>
        public CodeBuffer Buffer => _buffer;

        /// <summary>What is being edited. Null shows an empty, read-only editor.</summary>
        public ICodeDocumentSource Source
        {
            get => _source;
            set
            {
                if (ReferenceEquals(_source, value)) return;

                Unbind();

                _source = value;

                if (panel != null) Bind();
            }
        }

        /// <summary>True when there are edits that have not been saved.</summary>
        public bool IsDirty => _buffer != null && _buffer.IsDirty;

        /// <summary>Whether the bar above the text is shown.</summary>
        public bool ShowToolbar
        {
            get => _toolbar.style.display != DisplayStyle.None;
            set => _toolbar.style.display = value ? DisplayStyle.Flex : DisplayStyle.None;
        }

        #endregion

        #region Methods

        /// <summary>
        /// A host for use inside an Inspector, where nothing gives it a height: it takes the
        /// height set in Project Settings and follows that setting when it changes.
        /// </summary>
        public static CodeEditorHost CreateForInspector(ICodeDocumentSource source)
        {
            var host = new CodeEditorHost { _inspectorSized = true, Source = source };

            host.style.flexGrow = 0f;
            host.style.height = CodeEditorSettings.instance.InspectorHeight;

            return host;
        }

        /// <summary>Writes the text out.</summary>
        /// <returns>False when there was nothing to write to, or the write failed.</returns>
        public bool Save()
        {
            if (_buffer == null) return false;

            if (_buffer.Save())
            {
                _notice = null;
                Refresh();

                return true;
            }

            _notice = _buffer.IsReadOnly ? "This file is read-only, so it was not saved." : "The file could not be written. It may be open in another program or on a read-only disk.";

            Refresh();

            return false;
        }

        /// <summary>Throws away unsaved edits and loads what is stored.</summary>
        public void Revert()
        {
            _notice = null;
            _buffer?.Revert();

            Refresh();
        }

        /// <summary>
        /// Runs the text as it is in the editor, saved or not, and shows what it prints in
        /// the console. An error puts the caret on the line it happened on.
        /// </summary>
        /// <returns>False when the document's language has nothing to run a script with.</returns>
        public bool Run()
        {
            IScriptExecutor executor = _buffer != null ? _editor.Session?.GetService<IScriptExecutor>() : null;

            if (executor == null) return false;

            CodeEditorSettings.instance.ShowConsole = true;

            string name = _source.DisplayName;

            _console.Write(OutputStream.Echo, "Running " + name);

            ExecutionResult result;

            try
            {
                result = executor.Execute(_buffer.Document.GetText(), name, _console);
            }
            catch (Exception exception)
            {
                // An executor is expected to report errors, not throw them.
                result = ExecutionResult.Failure(exception.GetType().Name, exception.Message);
            }

            _console.Report(result);

            if (!result.Succeeded && result.ErrorLine >= 0)
            {
                CodeDocument document = _buffer.Document;
                TextSpan line = document.GetLineSpan(Math.Min(result.ErrorLine, document.LineCount - 1));
                string text = document.GetText(line);
                var indent = 0;

                while (indent < text.Length && char.IsWhiteSpace(text[indent])) indent++;

                _editor.Select(line.Start + indent, line.Start + indent);
            }

            return true;
        }

        /// <summary>Puts the caret at the start of a line, counted from one, and scrolls to it.</summary>
        public void GoToLine(int line)
        {
            if (line < 1) return;

            if (_buffer == null)
            {
                _pendingLine = line;
                return;
            }

            CodeDocument document = _buffer.Document;
            int offset = document.GetLineSpan(Math.Min(line, document.LineCount) - 1).Start;

            _editor.Select(offset, offset);
            _editor.Focus();
        }

        private void Bind()
        {
            if (_buffer != null || _source == null) return;

            _buffer = CodeBuffer.Acquire(_source);
            _buffer.StateChanged += OnBufferStateChanged;
            _buffer.Reloaded += OnBufferReloaded;
            _buffer.Document.LanguageChanged += OnLanguageChanged;

            CodeSessionStore.instance.BeforeSave += StoreView;

            _editor.Source = _source;
            _editor.Document = _buffer.Document;

            if (_buffer.TryGetView(out CodeSelection selection, out Vector2 scroll))
            {
                // Folded first, so the scroll position means the rows it was taken from.
                _editor.RestoreFolds(_buffer.GetFolds());
                _editor.Select(selection.Anchor, selection.Caret, false);
                _editor.ScrollOffset = scroll;
            }

            if (_pendingLine > 0)
            {
                int line = _pendingLine;

                _pendingLine = -1;
                GoToLine(line);
            }

            _notice = null;

            Refresh();
            StateChanged?.Invoke(this);
        }

        private void Unbind()
        {
            if (_buffer == null) return;

            StoreView();

            CodeSessionStore.instance.BeforeSave -= StoreView;

            _historyLanguage = null;

            _buffer.StateChanged -= OnBufferStateChanged;
            _buffer.Reloaded -= OnBufferReloaded;
            _buffer.Document.LanguageChanged -= OnLanguageChanged;
            _buffer.Release();
            _buffer = null;

            StateChanged?.Invoke(this);
        }

        private void StoreView()
        {
            _buffer?.StoreView(_editor.Selection, _editor.ScrollOffset, _editor.FoldedRanges);
        }

        private void OnAttachToPanel(AttachToPanelEvent evt)
        {
            CodeEditorSettings.Changed += ApplySettings;

            ApplySettings();
            Bind();
        }

        private void OnDetachFromPanel(DetachFromPanelEvent evt)
        {
            CodeEditorSettings.Changed -= ApplySettings;

            Unbind();
        }

        private void ApplySettings()
        {
            CodeEditorSettings settings = CodeEditorSettings.instance;

            settings.ApplyTo(_editor);
            settings.ApplyTo(_console);

            if (_inspectorSized) style.height = settings.InspectorHeight;
            if (_dragPointer < 0) _consolePane.style.height = settings.ConsoleHeight;

            RefreshConsole();
        }

        private void OnBufferStateChanged(CodeBuffer buffer)
        {
            Refresh();
            StateChanged?.Invoke(this);
        }

        // The whole text was replaced from disk, which leaves the caret at the top. Putting it
        // back on the line it was on is what makes a quiet reload feel like nothing happened.
        private void OnBufferReloaded(CodeBuffer buffer)
        {
            CodeDocument document = buffer.Document;
            int line = Math.Min(_caret.Line, document.LineCount - 1);
            TextSpan span = document.GetLineSpan(line);
            int offset = span.Start + Math.Min(_caret.Column, span.Length);

            _editor.Select(offset, offset, false);
        }

        private void OnLanguageChanged(CodeDocument document)
        {
            // The editor rebuilds its session in answer to the same event; look afterwards.
            schedule.Execute(Refresh);
        }

        private void OnSelectionChanged(CodeEditorElement editor)
        {
            _caret = editor.Document.GetPosition(editor.Selection.Caret);
        }

        private void OnDiagnosticsChanged(CodeEditorElement editor)
        {
            RefreshProblems();
        }

        private void Refresh()
        {
            bool open = _buffer != null;
            bool readOnly = !open || _buffer.IsReadOnly;

            _editor.IsReadOnly = readOnly;

            _name.text = open ? _source.DisplayName + (_buffer.IsDirty ? DirtyMark : string.Empty) : string.Empty;
            _name.tooltip = _source is AssetFileSource asset ? asset.AssetPath : string.Empty;
            _note.text = open && readOnly ? "Read-only" : string.Empty;
            _language.text = _editor.Session?.Language?.DisplayName ?? (open ? "Plain text" : string.Empty);

            _save.SetEnabled(open && !readOnly && (_buffer.IsDirty || _buffer.Conflict == CodeBufferConflict.Missing));
            _revert.SetEnabled(open && _buffer.IsDirty && _buffer.Conflict != CodeBufferConflict.Missing);

            CodeBufferConflict conflict = open ? _buffer.Conflict : CodeBufferConflict.None;
            string message = _notice;

            if (conflict == CodeBufferConflict.ChangedOutside) message = "This file was changed outside the code editor while it had unsaved edits here.";
            else if (conflict == CodeBufferConflict.Missing && open) message = "This file is no longer on disk. Saving will create it again.";

            _bannerText.text = message ?? string.Empty;
            _banner.EnableInClassList(BannerShownClassName, message != null);

            bool choice = conflict == CodeBufferConflict.ChangedOutside;

            _keep.style.display = choice ? DisplayStyle.Flex : DisplayStyle.None;
            _reload.style.display = choice ? DisplayStyle.Flex : DisplayStyle.None;

            RefreshProblems();
            RefreshRunning();
        }

        // What the language of the document can do decides whether there is a Run button,
        // and whether there is a console to show.
        private void RefreshRunning()
        {
            ICodeLanguageSession session = _buffer != null ? _editor.Session : null;
            bool interactive = session?.GetService<IReplSession>() != null;

            _canRun = session?.GetService<IScriptExecutor>() != null;
            _hasConsole = _canRun || interactive;

            _run.style.display = _canRun ? DisplayStyle.Flex : DisplayStyle.None;
            _consoleToggle.style.display = _hasConsole ? DisplayStyle.Flex : DisplayStyle.None;

            string language = _hasConsole ? _buffer.Document.LanguageId : null;

            _console.LanguageId = language;
            _console.ShowInput = interactive;
            _resetConsole.style.display = interactive ? DisplayStyle.Flex : DisplayStyle.None;

            if (!string.Equals(language, _historyLanguage, StringComparison.Ordinal))
            {
                _historyLanguage = language;
                _console.SetHistory(CodeSessionStore.instance.GetConsoleHistory(language));
            }

            RefreshConsole();
        }

        private void RefreshConsole()
        {
            bool shown = _hasConsole && CodeEditorSettings.instance.ShowConsole;

            _consoleToggle.SetValueWithoutNotify(shown);
            _splitter.EnableInClassList(ConsolePaneShownClassName, shown);
            _consolePane.EnableInClassList(ConsolePaneShownClassName, shown);
        }

        private void OnConsoleSubmitted(string source, ExecutionResult result)
        {
            if (_historyLanguage != null) CodeSessionStore.instance.SetConsoleHistory(_historyLanguage, _console.History);
        }

        private void OnSplitterPointerDown(PointerDownEvent evt)
        {
            if (evt.button != 0 || _dragPointer >= 0) return;

            _dragPointer = evt.pointerId;
            _dragStartY = evt.position.y;
            _dragStartHeight = _consolePane.resolvedStyle.height;

            _splitter.CapturePointer(evt.pointerId);
            evt.StopPropagation();
        }

        private void OnSplitterPointerMove(PointerMoveEvent evt)
        {
            if (evt.pointerId != _dragPointer) return;

            // Dragging up makes the console taller. The text above always keeps a few lines.
            float most = Math.Max(CodeEditorSettings.MinConsoleHeight, _editor.resolvedStyle.height + _consolePane.resolvedStyle.height - MinEditorHeight);
            float height = Mathf.Clamp(_dragStartHeight - (evt.position.y - _dragStartY), CodeEditorSettings.MinConsoleHeight, most);

            _consolePane.style.height = height;
            evt.StopPropagation();
        }

        private void OnSplitterPointerUp(PointerUpEvent evt)
        {
            if (evt.pointerId != _dragPointer) return;

            EndSplitterDrag(true);
            evt.StopPropagation();
        }

        private void OnSplitterCaptureOut(PointerCaptureOutEvent evt)
        {
            if (_dragPointer >= 0) EndSplitterDrag(false);
        }

        private void EndSplitterDrag(bool release)
        {
            int pointer = _dragPointer;

            _dragPointer = -1;

            if (release && _splitter.HasPointerCapture(pointer)) _splitter.ReleasePointer(pointer);

            // Written once at the end: every other editor follows the setting, and none of
            // them needs to follow the drag.
            CodeEditorSettings.instance.ConsoleHeight = Mathf.RoundToInt(_consolePane.resolvedStyle.height);
        }

        private void RefreshProblems()
        {
            int errors = 0, warnings = 0;
            IReadOnlyList<CodeDiagnostic> diagnostics = _editor.Diagnostics;

            for (var i = 0; i < diagnostics.Count; i++)
            {
                if (diagnostics[i].Severity == DiagnosticSeverity.Error) errors++;
                else if (diagnostics[i].Severity == DiagnosticSeverity.Warning) warnings++;
            }

            string text = string.Empty;

            if (errors > 0) text = errors == 1 ? "1 error" : errors + " errors";
            if (warnings > 0) text += (text.Length > 0 ? ", " : string.Empty) + (warnings == 1 ? "1 warning" : warnings + " warnings");

            _problems.text = text;
            _problems.style.display = text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _problems.EnableInClassList(ProblemsErrorClassName, errors > 0);
        }

        // Jumps to the first problem after the caret, going round to the top after the last.
        private void GoToNextProblem()
        {
            IReadOnlyList<CodeDiagnostic> diagnostics = _editor.Diagnostics;

            if (diagnostics.Count == 0) return;

            int caret = _editor.Selection.Caret;
            var next = 0;

            for (var i = 0; i < diagnostics.Count; i++)
            {
                if (diagnostics[i].Span.Start <= caret) continue;

                next = i;
                break;
            }

            int start = diagnostics[next].Span.Start;

            _editor.Select(start, start);
            _editor.Focus();
        }

        private void KeepEdits()
        {
            _buffer?.KeepEdits();
        }

        #endregion

        #region Constructors

        public CodeEditorHost()
        {
            AddToClassList(UssClassName);

            StyleSheet sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(StyleSheetPath);

            if (sheet != null) styleSheets.Add(sheet);

            _toolbar = new Toolbar();
            _toolbar.AddToClassList(ToolbarClassName);

            _name = new Label();
            _name.AddToClassList(NameClassName);

            _note = new Label();
            _note.AddToClassList(NoteClassName);

            _problems = new ToolbarButton(GoToNextProblem) { tooltip = "Go to the next problem" };
            _problems.AddToClassList(ProblemsClassName);

            _language = new Label();
            _language.AddToClassList(NoteClassName);

            _run = new ToolbarButton(() => Run()) { text = "Run", tooltip = "Run the text as it is now, saved or not (F5 in the Code Editor window)" };

            _consoleToggle = new ToolbarToggle { text = "Console", tooltip = "Show or hide the console under the editor" };
            _consoleToggle.RegisterValueChangedCallback(evt => CodeEditorSettings.instance.ShowConsole = evt.newValue);

            _revert = new ToolbarButton(Revert) { text = "Revert", tooltip = "Throw away unsaved edits and load the file again" };
            _save = new ToolbarButton(() => Save()) { text = "Save", tooltip = "Write the file (Ctrl+S)" };

            _toolbar.Add(_name);
            _toolbar.Add(_note);
            _toolbar.Add(new ToolbarSpacer { flex = true });
            _toolbar.Add(_problems);
            _toolbar.Add(_language);
            _toolbar.Add(_run);
            _toolbar.Add(_consoleToggle);
            _toolbar.Add(_revert);
            _toolbar.Add(_save);

            _banner = new VisualElement();
            _banner.AddToClassList(BannerClassName);

            _bannerText = new Label();
            _bannerText.AddToClassList(BannerTextClassName);

            _keep = new Button(KeepEdits) { text = "Keep my edits", tooltip = "Carry on; saving will overwrite what the other program wrote" };
            _reload = new Button(Revert) { text = "Reload from disk", tooltip = "Throw away the edits made here and load the file as it is now" };

            _banner.Add(_bannerText);
            _banner.Add(_keep);
            _banner.Add(_reload);

            _editor = new CodeEditorElement { IsReadOnly = true };
            _editor.SaveRequested += _ => Save();
            _editor.SelectionChanged += OnSelectionChanged;
            _editor.DiagnosticsChanged += OnDiagnosticsChanged;

            _splitter = new VisualElement();
            _splitter.AddToClassList(SplitterClassName);
            _splitter.RegisterCallback<PointerDownEvent>(OnSplitterPointerDown);
            _splitter.RegisterCallback<PointerMoveEvent>(OnSplitterPointerMove);
            _splitter.RegisterCallback<PointerUpEvent>(OnSplitterPointerUp);
            _splitter.RegisterCallback<PointerCaptureOutEvent>(OnSplitterCaptureOut);

            _console = new CodeConsoleElement();
            _console.Submitted += OnConsoleSubmitted;

            var consoleBar = new Toolbar();

            var consoleTitle = new Label("Console");
            consoleTitle.AddToClassList(NoteClassName);

            _resetConsole = new ToolbarButton(_console.ResetSession) { text = "Reset", tooltip = "Start the console's session afresh, forgetting its variables" };

            consoleBar.Add(consoleTitle);
            consoleBar.Add(new ToolbarSpacer { flex = true });
            consoleBar.Add(_resetConsole);
            consoleBar.Add(new ToolbarButton(_console.ClearOutput) { text = "Clear", tooltip = "Empty the console's output (Ctrl+L in the console)" });

            _consolePane = new VisualElement();
            _consolePane.AddToClassList(ConsolePaneClassName);
            _consolePane.Add(consoleBar);
            _consolePane.Add(_console);

            Add(_toolbar);
            Add(_banner);
            Add(_editor);
            Add(_splitter);
            Add(_consolePane);

            RegisterCallback<AttachToPanelEvent>(OnAttachToPanel);
            RegisterCallback<DetachFromPanelEvent>(OnDetachFromPanel);

            Refresh();
        }

        #endregion
    }
}
