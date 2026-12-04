using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code.Tests
{
    /// <summary>
    /// The editor element's bookkeeping: document, window of lines, field text and selection
    /// staying in step. Layout, drawing and real key presses need a visible, focused window
    /// and are checked by hand.
    /// </summary>
    public sealed class CodeEditorElementTests
    {
        #region Fields

        private EditorWindow _host;

        #endregion

        #region Methods

        [TearDown]
        public void TearDown()
        {
            if (_host != null) _host.Close();

            _host = null;
        }

        [Test]
        public void OutsideAPanel_TextAndSelectionStillWork()
        {
            var editor = new CodeEditorElement { Text = "one\r\ntwo" };

            Assert.AreEqual("one\ntwo", editor.Text);
            Assert.IsNull(editor.Session);

            editor.Select(-3, 999);

            Assert.AreEqual(new CodeSelection(0, 7), editor.Selection);
        }

#if UNITY_6000_3_OR_NEWER
        [Test]
        public void VertexTint_ColoursTheLastLine_DespiteTheFieldsTrailingGlyph()
        {
            // greet("world") has 14 visible characters; as the field's last line it meshes 15.
            Assert.IsTrue(VertexTintColorizer.GlyphsMatchLine(14, 14, lastLine: false));
            Assert.IsTrue(VertexTintColorizer.GlyphsMatchLine(14, 15, lastLine: true));
            Assert.IsTrue(VertexTintColorizer.GlyphsMatchLine(14, 14, lastLine: true));

            // Anywhere else a mismatch still leaves the line plain rather than coloured wrongly.
            Assert.IsFalse(VertexTintColorizer.GlyphsMatchLine(14, 15, lastLine: false));
            Assert.IsFalse(VertexTintColorizer.GlyphsMatchLine(14, 16, lastLine: true));
            Assert.IsFalse(VertexTintColorizer.GlyphsMatchLine(14, 13, lastLine: true));
        }
#endif

        [Test]
        public void Document_NullGivesAFreshEmptyDocument()
        {
            var editor = new CodeEditorElement { Text = "abc" };
            CodeDocument before = editor.Document;

            editor.Document = null;

            Assert.IsNotNull(editor.Document);
            Assert.AreNotSame(before, editor.Document);
            Assert.AreEqual(string.Empty, editor.Text);
        }

        [Test]
        public void InAPanel_ASessionExistsForTheLanguage()
        {
            CodeEditorElement editor = Host("x = 1", "python");

            Assert.IsNotNull(editor.Session);
            Assert.AreEqual("python", editor.Session.Language.Id);
            Assert.IsNotNull(editor.Tokens);

            editor.LanguageId = "csharp";

            Assert.AreEqual("csharp", editor.Session.Language.Id);

            editor.LanguageId = null;

            Assert.IsNotNull(editor.Session);
            Assert.IsNull(editor.Tokens);
        }

        [Test]
        public void LeavingThePanel_ReleasesTheSession()
        {
            CodeEditorElement editor = Host("x = 1", "python");

            editor.RemoveFromHierarchy();

            Assert.IsNull(editor.Session);
            Assert.IsNull(editor.Tokens);

            _host.rootVisualElement.Add(editor);

            Assert.IsNotNull(editor.Session);
        }

        [Test]
        public void ASmallDocument_IsHeldWholeInTheField()
        {
            CodeEditorElement editor = Host("a\nb\nc", null);

            Assert.AreEqual("a\nb\nc", editor.Field.value);
            Assert.AreEqual(3, editor.Window.LineCount);
        }

        [Test]
        public void ALargeDocument_IsOnlyPartlyInTheField()
        {
            CodeEditorElement editor = Host(Lines(5000), null);
            TextWindow window = editor.Window;

            Assert.Less(window.LineCount, 500);
            Assert.AreEqual(0, window.FirstLine);
            Assert.AreEqual(editor.Document.GetText(TextSpan.FromBounds(window.Start, window.End)), editor.Field.value);
        }

        [Test]
        public void TypingInTheField_EditsTheDocument()
        {
            CodeEditorElement editor = Host(Lines(5000), null);
            string field = editor.Field.value;

            // As if "XY" had been typed at the start of the third line.
            int at = field.IndexOf("line 2", System.StringComparison.Ordinal);

            editor.Field.value = field.Insert(at, "XY");

            Assert.AreEqual("XYline 2", editor.Document.GetText(editor.Document.GetLineSpan(2)));
            Assert.AreEqual(5000, editor.Document.LineCount);
            Assert.AreEqual(editor.Window.Text, editor.Field.value);
        }

        [Test]
        public void TypingALineBreakInTheField_GrowsTheWindowWithIt()
        {
            CodeEditorElement editor = Host(Lines(5000), null);
            int linesInWindow = editor.Window.LineCount;
            string field = editor.Field.value;

            editor.Field.value = field.Insert(field.IndexOf("line 2", System.StringComparison.Ordinal), "new\n");

            Assert.AreEqual(5001, editor.Document.LineCount);
            Assert.AreEqual("new", editor.Document.GetText(editor.Document.GetLineSpan(2)));
            Assert.AreEqual(linesInWindow + 1, editor.Window.LineCount);
            Assert.AreEqual(editor.Window.Text, editor.Field.value);
        }

        [Test]
        public void AnEditFromOutside_ReachesTheField()
        {
            CodeEditorElement editor = Host("abc\ndef", null);

            editor.Document.Apply(new TextChange(0, 1, "ZZ"));

            Assert.AreEqual("ZZbc\ndef", editor.Field.value);
        }

        [Test]
        public void AnEditFromOutside_CarriesTheSelectionAlong()
        {
            CodeEditorElement editor = Host("abc\ndef", null);

            editor.Select(5, 6);
            editor.Document.Apply(new TextChange(0, 0, "12"));

            Assert.AreEqual(new CodeSelection(7, 8), editor.Selection);
        }

        [Test]
        public void TwoEditorsOnOneDocument_BothFollowIt()
        {
            CodeEditorElement first = Host("abc", null);
            var second = new CodeEditorElement { Document = first.Document };

            _host.rootVisualElement.Add(second);

            first.Field.value = "abXc";

            Assert.AreEqual("abXc", second.Field.value);
            Assert.AreEqual("abXc", first.Document.GetText());
        }

        [Test]
        public void UndoAndRedo_GoThroughTheDocumentAndMoveTheCaret()
        {
            CodeEditorElement editor = Host("abc", null);

            editor.Document.Apply(new TextChange(3, 0, "def"), false);

            Assert.IsTrue(editor.Undo());
            Assert.AreEqual("abc", editor.Text);
            Assert.AreEqual("abc", editor.Field.value);

            Assert.IsTrue(editor.Redo());
            Assert.AreEqual("abcdef", editor.Text);
            Assert.AreEqual(6, editor.Selection.End);

            Assert.IsFalse(editor.Redo());
        }

        [Test]
        public void ReadOnly_RefusesUndo()
        {
            CodeEditorElement editor = Host("abc", null);

            editor.Document.Apply(new TextChange(3, 0, "def"), false);
            editor.IsReadOnly = true;

            Assert.IsFalse(editor.Undo());
            Assert.AreEqual("abcdef", editor.Text);
        }

        [Test]
        public void SettingText_PutsTheCaretAtTheTop()
        {
            CodeEditorElement editor = Host("abc\ndef", null);

            editor.Select(7, 7);
            editor.Text = "something else entirely";

            Assert.AreEqual(CodeSelection.At(0), editor.Selection);
            Assert.AreEqual("something else entirely", editor.Field.value);
        }

        [Test]
        public void SelectionChanged_IsRaisedBySelect()
        {
            CodeEditorElement editor = Host("abc\ndef", null);
            var raised = 0;

            editor.SelectionChanged += _ => raised++;
            editor.Select(1, 2);

            Assert.AreEqual(1, raised);
            Assert.AreEqual(new CodeSelection(1, 2), editor.Selection);
        }

        [Test]
        public void ColorizerMode_CanBeSwitchedWhileShown()
        {
            CodeEditorElement editor = Host("x = '<b>'", "python");

            editor.ColorizerMode = CodeColorizerMode.Overlay;

            Assert.IsTrue(editor.ClassListContains(OverlayColorizer.OverlayClassName));
            Assert.IsNotNull(editor.Canvas.Q(className: OverlayColorizer.LayerClassName));

            editor.ColorizerMode = CodeColorizerMode.None;

            Assert.IsFalse(editor.ClassListContains(OverlayColorizer.OverlayClassName));
            Assert.IsNull(editor.Canvas.Q(className: OverlayColorizer.LayerClassName));
        }

        [Test]
        public void InAPanel_MistakesAreFoundAndUnderlined()
        {
            CodeEditorElement editor = Host("x = (1\ny = 2", "python");

            var raised = 0;

            editor.DiagnosticsChanged += _ => raised++;

            Assert.IsTrue(editor.Analysis.Flush());
            Assert.AreEqual(1, editor.Diagnostics.Count);
            Assert.AreEqual(new TextSpan(4, 1), editor.Diagnostics[0].Span);
            Assert.AreEqual(1, raised);

            editor.Tick();

            Assert.AreEqual(1, editor.DiagnosticMarks.MarkCount);
            Assert.Greater(editor.DiagnosticMarks.GetMark(0).Right, editor.DiagnosticMarks.GetMark(0).Left);
        }

        [Test]
        public void FixingAMistake_RemovesItsUnderline()
        {
            CodeEditorElement editor = Host("x = (1", "python");

            editor.Analysis.Flush();
            editor.Tick();

            Assert.AreEqual(1, editor.DiagnosticMarks.MarkCount);

            editor.Document.Apply(new TextChange(6, 0, ")"));
            editor.Analysis.Flush();
            editor.Tick();

            Assert.AreEqual(0, editor.Diagnostics.Count);
            Assert.AreEqual(0, editor.DiagnosticMarks.MarkCount);
        }

        [Test]
        public void TypingBeforeAMistake_MovesItsDiagnosticAtOnce()
        {
            CodeEditorElement editor = Host("x = (1", "python");

            editor.Analysis.Flush();
            editor.Document.Apply(new TextChange(0, 0, "ab"));

            Assert.AreEqual(new TextSpan(6, 1), editor.Diagnostics[0].Span);
        }

        [Test]
        public void ShowDiagnostics_Off_ChecksNothing()
        {
            CodeEditorElement editor = Host("x = (1", "python");

            editor.Analysis.Flush();
            editor.ShowDiagnostics = false;
            editor.Tick();

            Assert.IsNull(editor.Analysis);
            Assert.AreEqual(0, editor.Diagnostics.Count);
            Assert.AreEqual(0, editor.DiagnosticMarks.MarkCount);

            editor.ShowDiagnostics = true;

            Assert.IsTrue(editor.Analysis.Flush());
            Assert.AreEqual(1, editor.Diagnostics.Count);
        }

        [Test]
        public void PlainText_HasNoDiagnostics()
        {
            CodeEditorElement editor = Host("x = (1", null);

            Assert.IsTrue(editor.Analysis.Flush());
            Assert.AreEqual(0, editor.Diagnostics.Count);
        }

        [Test]
        public void OutsideAPanel_ThereAreNoDiagnostics()
        {
            var editor = new CodeEditorElement { Text = "x = (1", LanguageId = "python" };

            Assert.AreEqual(0, editor.Diagnostics.Count);
            Assert.IsNull(editor.Analysis);
        }

        [Test]
        public void Breakpoints_ToggleAndFollowTheirLinesThroughEdits()
        {
            CodeEditorElement editor = Host("a\nb\nc\nd", null);
            var changes = 0;

            editor.ShowBreakpoints = true;
            editor.BreakpointsChanged += _ => changes++;

            Assert.IsTrue(editor.ToggleBreakpoint(1));
            Assert.IsTrue(editor.ToggleBreakpoint(3));
            Assert.IsFalse(editor.ToggleBreakpoint(3));
            Assert.IsTrue(editor.ToggleBreakpoint(3));
            Assert.AreEqual(4, changes);

            // A line added above moves both down.
            editor.Document.Apply(new TextChange(0, 0, "top\n"));
            CollectionAssert.AreEqual(new[] { 2, 4 }, editor.Breakpoints);

            // A line break typed at the start of a line pushes that line down too.
            int start = editor.Document.GetLineSpan(2).Start;
            editor.Document.Apply(new TextChange(start, 0, "\n"));
            CollectionAssert.AreEqual(new[] { 3, 5 }, editor.Breakpoints);

            // Typing within a line moves nothing.
            editor.Document.Apply(new TextChange(editor.Document.GetLineSpan(3).Start, 0, "xx"));
            CollectionAssert.AreEqual(new[] { 3, 5 }, editor.Breakpoints);

            // Joining a breakpoint's line to the one above keeps the breakpoint there.
            int end = editor.Document.GetLineSpan(2).End;
            editor.Document.Apply(new TextChange(end, 1, string.Empty));
            CollectionAssert.AreEqual(new[] { 2, 4 }, editor.Breakpoints);

            editor.SetBreakpoints(new[] { 0, -1, 0 });
            CollectionAssert.AreEqual(new[] { 0 }, editor.Breakpoints);
        }

        [Test]
        public void DebugSession_ShowsItsLine_AndReceivesBreakpoints()
        {
            CodeEditorElement editor = Host("a\nb\nc", null);
            var session = new FakeDebugSession();

            editor.ToggleBreakpoint(2);
            editor.DebugSession = session;

            CollectionAssert.AreEqual(new[] { 2 }, session.Breakpoints);
            Assert.AreEqual(-1, editor.ExecutionLine);

            session.Move(DebugState.Paused, 1);
            Assert.AreEqual(1, editor.ExecutionLine);
            Assert.IsTrue(editor.ExecutionPaused);

            editor.ToggleBreakpoint(0);
            CollectionAssert.AreEqual(new[] { 0, 2 }, session.Breakpoints);

            session.Move(DebugState.Running, 2);
            Assert.IsFalse(editor.ExecutionPaused);

            session.Move(DebugState.Ended, -1);
            Assert.AreEqual(-1, editor.ExecutionLine);

            editor.DebugSession = null;
            session.Move(DebugState.Paused, 1);
            Assert.AreEqual(-1, editor.ExecutionLine, "a session no longer followed is ignored");
        }

        private sealed class FakeDebugSession : IDebugSession
        {
            public int[] Breakpoints = new int[0];

            public string Name => "fake";
            public DebugState State { get; private set; }
            public int CurrentLine { get; private set; } = -1;
            public string StopReason => null;
            public ExecutionResult Result => ExecutionResult.Success();
            public double LinesPerSecond { get; set; }

            public event System.Action<IDebugSession> Changed;

            public void Move(DebugState state, int line)
            {
                State = state;
                CurrentLine = line;
                Changed?.Invoke(this);
            }

            public void Update(float deltaTime) { }
            public System.Collections.Generic.IReadOnlyList<DebugFrame> GetCallStack(bool includeVariables) => new DebugFrame[0];
            public void SetBreakpoints(System.Collections.Generic.IReadOnlyCollection<int> lines) => Breakpoints = System.Linq.Enumerable.ToArray(lines);
            public void Continue() { }
            public void Pause() { }
            public void StepInto() { }
            public void StepOver() { }
            public void StepOut() { }
            public void Stop() { }
            public void Dispose() { }
        }

        private CodeEditorElement Host(string text, string languageId)
        {
            _host = ScriptableObject.CreateInstance<HostWindow>();
            _host.ShowPopup();
            _host.position = new Rect(100f, 100f, 400f, 300f);

            var editor = new CodeEditorElement { Text = text, LanguageId = languageId };

            _host.rootVisualElement.Add(editor);

            return editor;
        }

        private static string Lines(int count)
        {
            var builder = new StringBuilder();

            for (var i = 0; i < count; i++)
            {
                if (i > 0) builder.Append('\n');

                builder.Append("line ").Append(i);
            }

            return builder.ToString();
        }

        #endregion

        #region Types

        private sealed class HostWindow : EditorWindow
        {
        }

        #endregion
    }
}
