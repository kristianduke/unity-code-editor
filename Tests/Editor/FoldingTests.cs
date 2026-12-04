using System.Collections.Generic;
using Hitbox.Code.CSharp;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Hitbox.Code.Tests
{
    public sealed class FoldingTests
    {
        #region Fields

        private const string Function = "def f():\n    a = 1\n    b = 2\nprint(f)";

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
        public void LineFolds_MapLinesToRowsAroundWhatTheyHide()
        {
            var folds = new LineFolds();

            folds.Fold(new FoldingRange(2, 5));
            folds.Fold(new FoldingRange(8, 9));

            Assert.AreEqual(8, folds.RowCount(12));

            int[] rows = { 0, 1, 2, 2, 2, 2, 3, 4, 5, 5, 6, 7 };

            for (var line = 0; line < rows.Length; line++) Assert.AreEqual(rows[line], folds.LineToRow(line), "line " + line);

            int[] lines = { 0, 1, 2, 6, 7, 8, 10, 11 };

            for (var row = 0; row < lines.Length; row++) Assert.AreEqual(lines[row], folds.RowToLine(row), "row " + row);

            Assert.IsTrue(folds.IsHidden(3));
            Assert.IsFalse(folds.IsHidden(2));
            Assert.IsTrue(folds.IsFolded(8));
        }

        [Test]
        public void LineFolds_RememberAFoldInsideAnother()
        {
            var folds = new LineFolds();

            folds.Fold(new FoldingRange(1, 8));
            folds.Fold(new FoldingRange(3, 5));

            Assert.AreEqual(7, folds.HiddenLineCount);

            folds.Unfold(1);

            Assert.AreEqual(2, folds.HiddenLineCount);
            Assert.IsTrue(folds.IsHidden(4));

            // Showing a line opens every fold around it.
            folds.Fold(new FoldingRange(1, 8));
            folds.Reveal(4);

            Assert.IsTrue(folds.IsEmpty);
        }

        [Test]
        public void LineFolds_FollowEdits()
        {
            var folds = new LineFolds();

            folds.Fold(new FoldingRange(5, 8));

            // Two lines added above: moved down.
            Assert.IsTrue(folds.Track(1, 1, 2, false));
            Assert.IsTrue(folds.IsFolded(7));

            // A change on the folded line alone: kept.
            Assert.IsFalse(folds.Track(7, 7, 0, false));
            Assert.IsTrue(folds.IsFolded(7));

            // A change after it: kept.
            Assert.IsFalse(folds.Track(12, 12, 1, false));

            // A change to a hidden line: opened.
            Assert.IsTrue(folds.Track(9, 9, 0, false));
            Assert.IsTrue(folds.IsEmpty);
        }

        [Test]
        public void TextWindow_LeavesFoldedLinesOutOfTheField()
        {
            var document = new CodeDocument(Function);
            var folds = new LineFolds();
            var window = new TextWindow();

            folds.Fold(new FoldingRange(0, 2));
            window.Set(document, folds, 0, 10);

            Assert.AreEqual("def f():\nprint(f)", window.Text);
            Assert.AreEqual(2, window.LineCount);
            Assert.AreEqual(3, window.GetLine(1));
            Assert.IsTrue(window.HasGaps);

            int hidden = document.GetLineSpan(1).Start + 2;
            int headerEnd = document.GetLineSpan(0).End;

            Assert.IsFalse(window.Contains(hidden));
            Assert.IsTrue(window.Contains(headerEnd));
            Assert.AreEqual(8, window.ToFieldIndex(hidden), "a hidden offset shows at the end of the folded line");
            Assert.AreEqual(headerEnd, window.ToDocumentOffset(8));
            Assert.AreEqual(document.GetLineSpan(3).Start, window.ToDocumentOffset(9));
        }

        [TestCase("def f():!\nprint(f)", "def f():!\n    a = 1\n    b = 2\nprint(f)")]
        [TestCase("def f():\n!print(f)", "def f():\n    a = 1\n    b = 2\n!print(f)")]
        [TestCase("def f():print(f)", "def f():\n    a = 1\n    b = 2print(f)")]
        [TestCase("def f()print(f)", "def f()print(f)")]
        public void TextWindow_TurnsAnEditAcrossAFoldIntoTheRightDocumentEdit(string fieldText, string expected)
        {
            var document = new CodeDocument(Function);
            var folds = new LineFolds();
            var window = new TextWindow();

            folds.Fold(new FoldingRange(0, 2));
            window.Set(document, folds, 0, 10);

            Assert.IsTrue(window.TryGetEdit(fieldText, out TextChange change));

            document.Apply(change);

            Assert.AreEqual(expected, document.GetText());
        }

        [Test]
        public void IndentationProvider_FoldsEachBlockToItsLastLineOfText()
        {
            var document = new CodeDocument("import x\n\ndef f(a):\n    if a:\n        return 1\n    return 2\n\nclass C:\n    pass\n");
            var ranges = new List<FoldingRange>();

            new IndentationFoldingProvider().GetFoldingRanges(document, null, ranges);
            ranges.Sort((a, b) => a.StartLine.CompareTo(b.StartLine));

            CollectionAssert.AreEqual(new[] { new FoldingRange(2, 5), new FoldingRange(3, 4), new FoldingRange(7, 8) }, ranges);
        }

        [Test]
        public void BracketProvider_FoldsBracesAndRegions_AndIgnoresBracesInComments()
        {
            var document = new CodeDocument(
                "class A\n" +
                "{\n" +
                "    void F()\n" +
                "    {\n" +
                "        int x = 1; // }\n" +
                "    }\n" +
                "    #region Fields\n" +
                "    int y;\n" +
                "    #endregion\n" +
                "}");

            var ranges = new List<FoldingRange>();

            using (var tokens = new LineTokenStore(document, CSharpTokenizer.Instance))
            {
                new BracketFoldingProvider().GetFoldingRanges(document, tokens, ranges);
            }

            ranges.Sort((a, b) => a.StartLine != b.StartLine ? a.StartLine.CompareTo(b.StartLine) : a.EndLine.CompareTo(b.EndLine));

            // Each opening brace alone on its line folds under the declaration above it, and the
            // closing brace stays visible.
            CollectionAssert.AreEqual(new[] { new FoldingRange(0, 8), new FoldingRange(2, 4), new FoldingRange(6, 8) }, ranges);
        }

        [Test]
        public void Editor_FoldingABlock_TakesItOutOfTheField()
        {
            CodeEditorElement editor = Host(Function, "python");

            CollectionAssert.AreEqual(new[] { new FoldingRange(0, 2) }, editor.FoldingRanges);
            Assert.IsTrue(editor.ToggleFold(0));
            Assert.AreEqual("def f():\nprint(f)", editor.Field.value);
            Assert.IsTrue(editor.IsLineHidden(1));

            Assert.IsTrue(editor.ToggleFold(0));
            Assert.AreEqual(Function, editor.Field.value);
        }

        [Test]
        public void Editor_FoldAtALineInsideABlock_FoldsThatBlock()
        {
            CodeEditorElement editor = Host(Function, "python");

            Assert.IsTrue(editor.Fold(2));
            Assert.IsTrue(editor.IsFolded(0));
            Assert.IsFalse(editor.Fold(3), "print(f) is in no block");
        }

        [Test]
        public void Editor_TypingOnTheFoldedLine_KeepsTheFold()
        {
            CodeEditorElement editor = Host(Function, "python");

            editor.ToggleFold(0);
            editor.Field.value = "def f(x):\nprint(f)";

            Assert.AreEqual("def f(x):\n    a = 1\n    b = 2\nprint(f)", editor.Document.GetText());
            Assert.IsTrue(editor.IsFolded(0));
            Assert.AreEqual("def f(x):\nprint(f)", editor.Field.value);
        }

        [Test]
        public void Editor_DeletingTheBreakAfterAFold_KeepsTheHiddenLines_AndUnfolds()
        {
            CodeEditorElement editor = Host(Function, "python");

            editor.ToggleFold(0);
            editor.Field.value = "def f():print(f)";

            Assert.AreEqual("def f():\n    a = 1\n    b = 2print(f)", editor.Document.GetText());
            Assert.IsFalse(editor.IsFolded(0));
            Assert.AreEqual(editor.Document.GetText(), editor.Field.value);
        }

        [Test]
        public void Editor_SelectingInsideAFold_UnfoldsIt()
        {
            CodeEditorElement editor = Host(Function, "python");

            editor.ToggleFold(0);
            editor.Select(14, 14);

            Assert.IsFalse(editor.IsFolded(0));
            Assert.AreEqual(Function, editor.Field.value);
        }

        [Test]
        public void Editor_FoldingAroundTheCaret_MovesItToTheFoldedLine()
        {
            CodeEditorElement editor = Host(Function, "python");

            editor.Select(14, 14);
            editor.ToggleFold(0);

            Assert.AreEqual(CodeSelection.At(8), editor.Selection);
        }

        [Test]
        public void Editor_AFoldMovesWithLinesAddedAboveIt()
        {
            CodeEditorElement editor = Host(Function, "python");

            editor.ToggleFold(0);
            editor.Document.Apply(new TextChange(0, 0, "# top\n"));

            Assert.IsTrue(editor.IsFolded(1));
            Assert.AreEqual("# top\ndef f():\nprint(f)", editor.Field.value);
        }

        [Test]
        public void Editor_ReplacingTheText_UnfoldsEverything()
        {
            CodeEditorElement editor = Host(Function, "python");

            editor.FoldAll();
            editor.Text = Function + "\n";

            Assert.AreEqual(0, editor.FoldedRanges.Count);
        }

        [Test]
        public void Editor_WithFoldingOff_HasNoRanges_AndUnfolds()
        {
            CodeEditorElement editor = Host(Function, "python");

            editor.ToggleFold(0);
            editor.ShowFolding = false;

            Assert.AreEqual(0, editor.FoldedRanges.Count);
            Assert.AreEqual(0, editor.FoldingRanges.Count);
            Assert.IsFalse(editor.ToggleFold(0));
        }

        [Test]
        public void Editor_RestoreFolds_FoldsOnlyRangesThatAreStillBlocks()
        {
            var editor = new CodeEditorElement { Text = Function, LanguageId = "python" };

            // Handed over before the editor is in a panel, as the Code Editor window does.
            editor.RestoreFolds(new[] { new FoldingRange(0, 2), new FoldingRange(1, 3) });

            Assert.AreEqual(0, editor.FoldedRanges.Count);

            _host = ScriptableObject.CreateInstance<HostWindow>();
            _host.ShowPopup();
            _host.rootVisualElement.Add(editor);

            CollectionAssert.AreEqual(new[] { new FoldingRange(0, 2) }, editor.FoldedRanges);

            editor.UnfoldAll();
            editor.RestoreFolds(new[] { new FoldingRange(0, 2) });

            Assert.IsTrue(editor.IsFolded(0), "applied at once when the editor is already shown");
        }

        [Test]
        public void IndentGuides_RunThroughBlankLinesInsideABlock_ButNotAfterIt()
        {
            var document = new CodeDocument("def f():\n    if a:\n        b\n\n    c\n\nd");
            var guides = new IndentGuides();

            guides.Rebuild(document, 4, 4);

            Assert.AreEqual(4, guides.Step);

            int[] counts = { 0, 1, 2, 1, 1, 0, 0 };

            for (var line = 0; line < counts.Length; line++) Assert.AreEqual(counts[line], guides.GetGuideCount(line), "line " + line);
        }

        [Test]
        public void IndentGuides_FindTheIndentWidthTheTextUses()
        {
            var guides = new IndentGuides();

            guides.Rebuild(new CodeDocument("if a:\n  b\n  if c:\n    d"), 4, 4);
            Assert.AreEqual(2, guides.Step);
            Assert.AreEqual(2, guides.GetGuideCount(3));

            guides.Rebuild(new CodeDocument("x\ny"), 4, 3);
            Assert.AreEqual(3, guides.Step, "nothing indented: the setting");
        }

        [TestCase(0, 0, 1, 4, TestName = "IndentGuides_ActiveBlock_OnTheLineThatOpensIt")]
        [TestCase(2, 4, 2, 3, TestName = "IndentGuides_ActiveBlock_TheInnermostAroundTheCaret")]
        [TestCase(4, 0, 1, 4, TestName = "IndentGuides_ActiveBlock_AfterAnInnerBlockEnds")]
        public void IndentGuides_ActiveBlock(int caretLine, int column, int first, int last)
        {
            var guides = new IndentGuides();

            guides.Rebuild(new CodeDocument("def f():\n    if a:\n        b\n        c\n    d\ne"), 4, 4);

            Assert.IsTrue(guides.TryGetActiveBlock(caretLine, out int activeColumn, out int activeFirst, out int activeLast));
            Assert.AreEqual(column, activeColumn);
            Assert.AreEqual(first, activeFirst);
            Assert.AreEqual(last, activeLast);
        }

        [Test]
        public void Editor_DrawsIndentGuides_AndHighlightsTheCaretsBlock()
        {
            CodeEditorElement editor = Host("def f():\n    if a:\n        b\nc", "python");

            editor.Select(20, 20);
            editor.Tick();

            IndentGuideLayer layer = editor.GuideLayer;

            Assert.AreEqual(2, layer.GuideCount);

            var active = 0;

            for (var i = 0; i < layer.GuideCount; i++) active += layer.GetGuide(i).Active ? 1 : 0;

            Assert.AreEqual(1, active);

            editor.ShowIndentGuides = false;
            editor.Tick();

            Assert.AreEqual(0, layer.GuideCount);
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

        #endregion

        #region Types

        private sealed class HostWindow : EditorWindow
        {
        }

        #endregion
    }
}
