using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Hitbox.Code.Tests
{
    public sealed class CodeDocumentTests
    {
        #region Methods

        [Test]
        public void EmptyDocument_HasOneEmptyLine()
        {
            var document = new CodeDocument();

            Assert.AreEqual(0, document.Length);
            Assert.AreEqual(1, document.LineCount);
            Assert.AreEqual(new TextSpan(0, 0), document.GetLineSpan(0));
        }

        [Test]
        public void LineEndings_AreNormalised()
        {
            var document = new CodeDocument("a\r\nb\rc\n");

            Assert.AreEqual("a\nb\nc\n", document.GetText());
            Assert.AreEqual(4, document.LineCount);

            document.Apply(new TextChange(0, 0, "x\r\n"));

            Assert.AreEqual("x\na\nb\nc\n", document.GetText());
            Assert.AreEqual(5, document.LineCount);
        }

        [Test]
        public void LineSpans_ExcludeTheLineBreak()
        {
            var document = new CodeDocument("ab\n\ncde");

            Assert.AreEqual(new TextSpan(0, 2), document.GetLineSpan(0));
            Assert.AreEqual(new TextSpan(3, 0), document.GetLineSpan(1));
            Assert.AreEqual(new TextSpan(4, 3), document.GetLineSpan(2));
        }

        [Test]
        public void Positions_RoundTrip()
        {
            var document = new CodeDocument("ab\n\ncde");

            for (var offset = 0; offset <= document.Length; offset++)
            {
                Assert.AreEqual(offset, document.GetOffset(document.GetPosition(offset)));
            }

            Assert.AreEqual(new LinePosition(2, 1), document.GetPosition(5));
            Assert.AreEqual(new LinePosition(0, 2), document.GetPosition(2));
            Assert.AreEqual(new LinePosition(1, 0), document.GetPosition(3));
        }

        [Test]
        public void GetOffset_ClampsPositionsOutsideTheText()
        {
            var document = new CodeDocument("ab\ncd");

            Assert.AreEqual(2, document.GetOffset(new LinePosition(0, 99)));
            Assert.AreEqual(5, document.GetOffset(new LinePosition(99, 99)));
            Assert.AreEqual(0, document.GetOffset(new LinePosition(-1, -1)));
        }

        [Test]
        public void Apply_RaisesChanged_AndBumpsVersion()
        {
            var document = new CodeDocument("hello");
            var seen = new List<TextChange>();

            document.Changed += (_, change) => seen.Add(change);

            int version = document.Version;

            document.Apply(new TextChange(5, 0, " world"));
            document.Apply(new TextChange(0, 5, "goodbye"));

            Assert.AreEqual("goodbye world", document.GetText());
            Assert.AreEqual(version + 2, document.Version);
            Assert.AreEqual(2, seen.Count);
            Assert.AreEqual(0, seen[1].Start);
            Assert.AreEqual(5, seen[1].OldLength);
            Assert.AreEqual("goodbye", seen[1].NewText);
        }

        [Test]
        public void Apply_OutsideTheText_Throws()
        {
            var document = new CodeDocument("abc");

            Assert.Throws<ArgumentOutOfRangeException>(() => document.Apply(new TextChange(2, 5, "x")));
            Assert.Throws<ArgumentOutOfRangeException>(() => document.Apply(new TextChange(-1, 0, "x")));
        }

        [Test]
        public void Apply_WithNothingToDo_ChangesNothing()
        {
            var document = new CodeDocument("abc");
            int version = document.Version;

            document.Apply(new TextChange(1, 0, string.Empty));

            Assert.AreEqual(version, document.Version);
            Assert.IsFalse(document.CanUndo);
        }

        [Test]
        public void Typing_UndoesAWordAtATime()
        {
            var document = new CodeDocument();

            Type(document, "hello world");

            Assert.IsTrue(document.Undo(out TextSpan selection));
            Assert.AreEqual("hello ", document.GetText());
            Assert.AreEqual(new TextSpan(6, 0), selection);

            Assert.IsTrue(document.Undo(out _));
            Assert.AreEqual("hello", document.GetText());

            Assert.IsTrue(document.Undo(out _));
            Assert.AreEqual(string.Empty, document.GetText());

            Assert.IsFalse(document.Undo(out _));
        }

        [Test]
        public void Redo_ReappliesWhatWasUndone()
        {
            var document = new CodeDocument();

            Type(document, "ab cd");

            document.Undo(out _);
            document.Undo(out _);

            Assert.AreEqual("ab", document.GetText());

            Assert.IsTrue(document.Redo(out TextSpan selection));
            Assert.AreEqual("ab ", document.GetText());
            Assert.AreEqual(new TextSpan(3, 0), selection);

            Assert.IsTrue(document.Redo(out _));
            Assert.AreEqual("ab cd", document.GetText());
            Assert.IsFalse(document.Redo(out _));
        }

        [Test]
        public void NewEdit_ClearsRedo()
        {
            var document = new CodeDocument();

            Type(document, "ab");
            document.Undo(out _);
            document.Apply(new TextChange(0, 0, "z"));

            Assert.IsFalse(document.CanRedo);
        }

        [Test]
        public void Backspace_MergesIntoOneStep()
        {
            var document = new CodeDocument("abcdef");

            document.Apply(new TextChange(5, 1, string.Empty));
            document.Apply(new TextChange(4, 1, string.Empty));
            document.Apply(new TextChange(3, 1, string.Empty));

            Assert.AreEqual("abc", document.GetText());
            Assert.IsTrue(document.Undo(out TextSpan selection));
            Assert.AreEqual("abcdef", document.GetText());
            Assert.AreEqual(new TextSpan(6, 0), selection);
            Assert.IsFalse(document.CanUndo);
        }

        [Test]
        public void BreakUndoMerge_SeparatesTwoBurstsOfTyping()
        {
            var document = new CodeDocument();

            Type(document, "ab");
            document.BreakUndoMerge();
            Type(document, "cd");

            document.Undo(out _);

            Assert.AreEqual("ab", document.GetText());
        }

        [Test]
        public void Commands_DoNotMerge()
        {
            var document = new CodeDocument();

            document.Apply(new TextChange(0, 0, "a"), false);
            document.Apply(new TextChange(1, 0, "b"), false);

            document.Undo(out _);

            Assert.AreEqual("a", document.GetText());
        }

        [Test]
        public void UndoGroup_ComesBackOutInOneStep()
        {
            var document = new CodeDocument("a\nb\nc");

            document.BeginUndoGroup();
            document.Apply(new TextChange(0, 0, "    "), false);
            document.Apply(new TextChange(6, 0, "    "), false);
            document.Apply(new TextChange(12, 0, "    "), false);
            document.EndUndoGroup();

            Assert.AreEqual("    a\n    b\n    c", document.GetText());

            Assert.IsTrue(document.Undo(out _));
            Assert.AreEqual("a\nb\nc", document.GetText());
            Assert.IsFalse(document.CanUndo);

            Assert.IsTrue(document.Redo(out _));
            Assert.AreEqual("    a\n    b\n    c", document.GetText());
        }

        [Test]
        public void SetText_ForgetsHistory()
        {
            var document = new CodeDocument();

            Type(document, "abc");
            document.SetText("xyz\n");

            Assert.AreEqual("xyz\n", document.GetText());
            Assert.AreEqual(2, document.LineCount);
            Assert.IsFalse(document.CanUndo);
        }

        [Test]
        public void Snapshot_IsUnaffectedByLaterEdits()
        {
            var document = new CodeDocument("one\ntwo", "python");
            DocumentSnapshot snapshot = document.Snapshot();

            Assert.AreSame(snapshot, document.Snapshot());

            document.Apply(new TextChange(0, 3, "1\n1"));

            Assert.AreEqual("one\ntwo", snapshot.Text);
            Assert.AreEqual(2, snapshot.LineCount);
            Assert.AreEqual("python", snapshot.LanguageId);
            Assert.AreEqual("two", snapshot.GetLine(1).ToString());
            Assert.AreNotSame(snapshot, document.Snapshot());
            Assert.Greater(document.Snapshot().Version, snapshot.Version);
        }

        [Test]
        public void LanguageChanged_IsRaisedOnlyOnARealChange()
        {
            var document = new CodeDocument(string.Empty, "python");
            var raised = 0;

            document.LanguageChanged += _ => raised++;

            document.LanguageId = "python";
            document.LanguageId = "csharp";

            Assert.AreEqual(1, raised);
        }

        [Test]
        public void RandomEdits_KeepTheLineIndexInStep([Values(1, 2, 3, 4)] int seed)
        {
            var random = new Random(seed);
            var document = new CodeDocument("alpha\nbeta\n\ngamma");

            string[] fragments = { "\n", "x", "\n\n", "ab\ncd", "  ", "\r\n", string.Empty };

            for (var step = 0; step < 400; step++)
            {
                int start = random.Next(document.Length + 1);
                int oldLength = random.Next(Math.Min(12, document.Length - start) + 1);

                document.Apply(new TextChange(start, oldLength, fragments[random.Next(fragments.Length)]));

                AssertLinesMatchText(document);
            }

            // Walk the whole history back and forth; the index must survive that too.
            while (document.Undo(out _)) AssertLinesMatchText(document);

            Assert.AreEqual("alpha\nbeta\n\ngamma", document.GetText());

            while (document.Redo(out _)) AssertLinesMatchText(document);
        }

        private static void Type(CodeDocument document, string text)
        {
            foreach (char c in text)
            {
                document.Apply(new TextChange(document.Length, 0, c.ToString()));
            }
        }

        private static void AssertLinesMatchText(CodeDocument document)
        {
            string[] expected = document.GetText().Split('\n');

            Assert.AreEqual(expected.Length, document.LineCount);

            for (var line = 0; line < expected.Length; line++)
            {
                Assert.AreEqual(expected[line], document.GetText(document.GetLineSpan(line)));
            }
        }

        #endregion
    }
}
