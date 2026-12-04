using NUnit.Framework;

namespace Hitbox.Code.Tests
{
    public sealed class EditorCommandsTests
    {
        #region Fields

        private static readonly IndentOptions Spaces = new IndentOptions(false, 4, 4);
        private static readonly IndentOptions Tabs = new IndentOptions(true, 4, 4);

        #endregion

        #region Methods

        [Test]
        public void Replace_PutsTheCaretAfterTheNewText()
        {
            var document = new CodeDocument("hello world");

            CodeSelection result = EditorCommands.Replace(document, new CodeSelection(6, 11), "there");

            Assert.AreEqual("hello there", document.GetText());
            Assert.AreEqual(CodeSelection.At(11), result);
        }

        [Test]
        public void Replace_TreatsABackwardSelectionLikeAForwardOne()
        {
            var document = new CodeDocument("hello world");

            CodeSelection result = EditorCommands.Replace(document, new CodeSelection(11, 6), "x");

            Assert.AreEqual("hello x", document.GetText());
            Assert.AreEqual(CodeSelection.At(7), result);
        }

        [Test]
        public void Replace_NormalisesLineEndingsOfPastedText()
        {
            var document = new CodeDocument("ab");

            CodeSelection result = EditorCommands.Replace(document, CodeSelection.At(1), "1\r\n2\r3");

            Assert.AreEqual("a1\n2\n3b", document.GetText());
            Assert.AreEqual(CodeSelection.At(6), result);
        }

        [Test]
        public void NewLine_WithoutALanguageCopiesTheIndentOfTheLineBeingLeft()
        {
            var document = new CodeDocument("    \tfoo");

            CodeSelection result = EditorCommands.NewLine(document, CodeSelection.At(document.Length), null, Spaces);

            Assert.AreEqual("    \tfoo\n    \t", document.GetText());
            Assert.AreEqual(CodeSelection.At(document.Length), result);
        }

        [Test]
        public void NewLine_AsksTheLanguageForTheIndent()
        {
            var document = new CodeDocument("if x:");

            EditorCommands.NewLine(document, CodeSelection.At(5), new FixedIndentation("  >"), Spaces);

            Assert.AreEqual("if x:\n  >", document.GetText());
        }

        [Test]
        public void NewLine_ReplacesTheSelection()
        {
            var document = new CodeDocument("abcdef");

            CodeSelection result = EditorCommands.NewLine(document, new CodeSelection(2, 4), null, Spaces);

            Assert.AreEqual("ab\nef", document.GetText());
            Assert.AreEqual(CodeSelection.At(3), result);
        }

        [TestCase(0, "    x")]
        [TestCase(1, "x   ")]
        public void Tab_WithSpacesGoesToTheNextIndentStop(int caret, string expected)
        {
            var document = new CodeDocument("x");

            EditorCommands.Tab(document, CodeSelection.At(caret), Spaces);

            Assert.AreEqual(expected, document.GetText());
        }

        [Test]
        public void Tab_CountsAnExistingTabAsReachingItsStop()
        {
            // The caret is drawn in column 5: the tab takes it to 4, the letter to 5.
            var document = new CodeDocument("\tx");

            EditorCommands.Tab(document, CodeSelection.At(2), Spaces);

            Assert.AreEqual("\tx   ", document.GetText());
        }

        [Test]
        public void Tab_WithTabsInsertsOne()
        {
            var document = new CodeDocument("ab");

            CodeSelection result = EditorCommands.Tab(document, CodeSelection.At(1), Tabs);

            Assert.AreEqual("a\tb", document.GetText());
            Assert.AreEqual(CodeSelection.At(2), result);
        }

        [Test]
        public void Tab_OverSeveralLinesIndentsThem()
        {
            var document = new CodeDocument("a\n\nb\nc");

            // From inside "a" to inside "b": the blank line between gets nothing.
            CodeSelection result = EditorCommands.Tab(document, new CodeSelection(1, 4), Spaces);

            Assert.AreEqual("    a\n\n    b\nc", document.GetText());
            Assert.AreEqual(new CodeSelection(5, 12), result);
        }

        [Test]
        public void Indent_LeavesOutALineTheSelectionOnlyReachesTheStartOf()
        {
            var document = new CodeDocument("a\nb\nc");

            EditorCommands.Indent(document, new CodeSelection(0, 2), Spaces);

            Assert.AreEqual("    a\nb\nc", document.GetText());
        }

        [Test]
        public void Indent_IsOneUndoStep()
        {
            var document = new CodeDocument("a\nb\nc");

            EditorCommands.Indent(document, new CodeSelection(0, 5), Spaces);

            Assert.AreEqual("    a\n    b\n    c", document.GetText());
            Assert.IsTrue(document.Undo(out _));
            Assert.AreEqual("a\nb\nc", document.GetText());
        }

        [Test]
        public void Outdent_TakesOffAtMostOneIndent()
        {
            var document = new CodeDocument("      a\n  b\n\tc\nd");

            CodeSelection result = EditorCommands.Outdent(document, new CodeSelection(0, document.Length), Spaces);

            Assert.AreEqual("  a\nb\nc\nd", document.GetText());
            Assert.AreEqual(new CodeSelection(0, document.Length), result);
        }

        [Test]
        public void Outdent_KeepsTheCaretOnItsCharacter()
        {
            var document = new CodeDocument("    abc");

            CodeSelection result = EditorCommands.Outdent(document, CodeSelection.At(6), Spaces);

            Assert.AreEqual("abc", document.GetText());
            Assert.AreEqual(CodeSelection.At(2), result);
        }

        [Test]
        public void Outdent_PullsACaretInsideTheRemovedIndentToTheLineStart()
        {
            var document = new CodeDocument("x\n    abc");

            CodeSelection result = EditorCommands.Outdent(document, CodeSelection.At(4), Spaces);

            Assert.AreEqual("x\nabc", document.GetText());
            Assert.AreEqual(CodeSelection.At(2), result);
        }

        [Test]
        public void Outdent_WithNothingToRemoveChangesNothing()
        {
            var document = new CodeDocument("abc");
            int version = document.Version;

            CodeSelection result = EditorCommands.Outdent(document, CodeSelection.At(1), Spaces);

            Assert.AreEqual(version, document.Version);
            Assert.AreEqual(CodeSelection.At(1), result);
        }

        [Test]
        public void ToggleLineComment_CommentsAtTheShallowestIndent()
        {
            var document = new CodeDocument("    a\n        b\n\n    c");

            EditorCommands.ToggleLineComment(document, new CodeSelection(0, document.Length), "#");

            Assert.AreEqual("    # a\n    #     b\n\n    # c", document.GetText());
        }

        [Test]
        public void ToggleLineComment_TwiceGivesBackTheOriginal()
        {
            const string source = "    a\n        b\n\n    c";
            var document = new CodeDocument(source);

            CodeSelection selection = EditorCommands.ToggleLineComment(document, new CodeSelection(0, document.Length), "//");

            EditorCommands.ToggleLineComment(document, selection, "//");

            Assert.AreEqual(source, document.GetText());
        }

        [Test]
        public void ToggleLineComment_CommentsAgainWhenOnlySomeLinesAreCommented()
        {
            var document = new CodeDocument("# a\nb");

            EditorCommands.ToggleLineComment(document, new CodeSelection(0, document.Length), "#");

            Assert.AreEqual("# # a\n# b", document.GetText());
        }

        [Test]
        public void ToggleLineComment_RemovesAMarkerThatHasNoSpaceAfterIt()
        {
            var document = new CodeDocument("#a");

            EditorCommands.ToggleLineComment(document, CodeSelection.At(0), "#");

            Assert.AreEqual("a", document.GetText());
        }

        [Test]
        public void ToggleLineComment_OnABlankLineStartsAComment()
        {
            var document = new CodeDocument("a\n\nb");

            CodeSelection result = EditorCommands.ToggleLineComment(document, CodeSelection.At(2), "#");

            Assert.AreEqual("a\n# \nb", document.GetText());
            Assert.AreEqual(CodeSelection.At(2), result);
        }

        [Test]
        public void ToggleLineComment_WithoutAMarkerDoesNothing()
        {
            var document = new CodeDocument("a");
            int version = document.Version;

            EditorCommands.ToggleLineComment(document, CodeSelection.At(0), null);

            Assert.AreEqual(version, document.Version);
        }

        [TestCase(2, 2)]
        [TestCase(5, 5)]
        [TestCase(6, 5)]
        [TestCase(8, 9)]
        [TestCase(20, 21)]
        public void MapOffset_FollowsAReplacement(int offset, int expected)
        {
            // Three characters at 5..8 become four.
            var change = new TextChange(5, 3, "wxyz");

            Assert.AreEqual(expected, EditorCommands.MapOffset(offset, change));
        }

        [Test]
        public void GetVisualColumn_CountsTabsToTheirStops()
        {
            var document = new CodeDocument("a\tb\t\tc");

            Assert.AreEqual(0, EditorCommands.GetVisualColumn(document, 0, 4));
            Assert.AreEqual(4, EditorCommands.GetVisualColumn(document, 2, 4));
            Assert.AreEqual(5, EditorCommands.GetVisualColumn(document, 3, 4));
            Assert.AreEqual(12, EditorCommands.GetVisualColumn(document, 5, 4));
        }

        #endregion

        #region Types

        private sealed class FixedIndentation : IIndentationService
        {
            private readonly string _indent;

            public string GetNewLineIndent(DocumentSnapshot snapshot, int offset, IndentOptions options)
            {
                return _indent;
            }

            public FixedIndentation(string indent)
            {
                _indent = indent;
            }
        }

        #endregion
    }
}
