using System;
using System.Text;
using NUnit.Framework;

namespace Hitbox.Code.Tests
{
    public sealed class TextWindowTests
    {
        #region Fields

        // U+1F600, which UTF-16 stores as two characters and the text field counts as one.
        private const string Emoji = "😀";

        #endregion

        #region Methods

        [Test]
        public void Set_HoldsWholeLinesWithoutTheFinalLineBreak()
        {
            var document = new CodeDocument("zero\none\ntwo\nthree");
            var window = new TextWindow();

            window.Set(document, 1, 2);

            Assert.AreEqual(1, window.FirstLine);
            Assert.AreEqual(2, window.LastLine);
            Assert.AreEqual(2, window.LineCount);
            Assert.AreEqual("one\ntwo", window.Text);
            Assert.AreEqual(5, window.Start);
            Assert.AreEqual(12, window.End);
        }

        [Test]
        public void Set_ClampsToTheDocument()
        {
            var document = new CodeDocument("a\nb");
            var window = new TextWindow();

            window.Set(document, -5, 50);

            Assert.AreEqual(0, window.FirstLine);
            Assert.AreEqual(1, window.LastLine);
            Assert.AreEqual("a\nb", window.Text);

            window.Set(document, 9, 3);

            Assert.AreEqual(1, window.FirstLine);
            Assert.AreEqual(1, window.LastLine);
            Assert.AreEqual("b", window.Text);
        }

        [Test]
        public void Contains_IncludesBothEnds()
        {
            var document = new CodeDocument("zero\none\ntwo");
            var window = new TextWindow();

            window.Set(document, 1, 1);

            Assert.IsFalse(window.Contains(4));
            Assert.IsTrue(window.Contains(5));
            Assert.IsTrue(window.Contains(8));
            Assert.IsFalse(window.Contains(9));
        }

        [Test]
        public void ToFieldIndex_ClampsOffsetsOutsideTheWindow()
        {
            var document = new CodeDocument("zero\none\ntwo");
            var window = new TextWindow();

            window.Set(document, 1, 1);

            Assert.AreEqual(0, window.ToFieldIndex(0));
            Assert.AreEqual(0, window.ToFieldIndex(5));
            Assert.AreEqual(2, window.ToFieldIndex(7));
            Assert.AreEqual(3, window.ToFieldIndex(8));
            Assert.AreEqual(3, window.ToFieldIndex(12));
        }

        [Test]
        public void Indices_CountASurrogatePairAsOneStep()
        {
            var document = new CodeDocument("skip\na" + Emoji + "b" + Emoji + "c");
            var window = new TextWindow();

            window.Set(document, 1, 1);

            // In the string:  a=0  pair=1,2  b=3  pair=4,5  c=6  end=7
            // For the caret:  a=0  pair=1    b=2  pair=3    c=4  end=5
            Assert.AreEqual(5, window.MaxFieldIndex);

            int[] offsets = { 0, 1, 3, 4, 6, 7 };

            for (var index = 0; index < offsets.Length; index++)
            {
                Assert.AreEqual(index, window.ToFieldIndex(window.Start + offsets[index]), "to field, step " + index);
                Assert.AreEqual(window.Start + offsets[index], window.ToDocumentOffset(index), "to document, step " + index);
            }
        }

        [Test]
        public void ToDocumentOffset_ClampsIndicesOutsideTheText()
        {
            var document = new CodeDocument("ab\ncd");
            var window = new TextWindow();

            window.Set(document, 1, 1);

            Assert.AreEqual(3, window.ToDocumentOffset(-4));
            Assert.AreEqual(5, window.ToDocumentOffset(99));
        }

        [Test]
        public void Indices_RoundTripOnRandomText()
        {
            var random = new Random(12345);
            var builder = new StringBuilder();

            for (var i = 0; i < 400; i++)
            {
                int pick = random.Next(10);

                if (pick == 0) builder.Append('\n');
                else if (pick == 1) builder.Append(Emoji);
                else builder.Append((char)('a' + random.Next(26)));
            }

            var document = new CodeDocument(builder.ToString());
            var window = new TextWindow();

            window.Set(document, 2, document.LineCount - 3);

            for (var index = 0; index <= window.MaxFieldIndex; index++)
            {
                int offset = window.ToDocumentOffset(index);

                Assert.AreEqual(index, window.ToFieldIndex(offset));
                Assert.IsFalse(offset > 0 && offset < document.Length && char.IsLowSurrogate(document[offset]), "an index must not fall inside a pair");
            }
        }

        [Test]
        public void TryGetEdit_SameTextIsNoEdit()
        {
            var document = new CodeDocument("a\nbc\nd");
            var window = new TextWindow();

            window.Set(document, 1, 1);

            Assert.IsFalse(window.TryGetEdit("bc", out _));
        }

        [TestCase("bXc", 3, 0, "X")]
        [TestCase("bc!", 4, 0, "!")]
        [TestCase("?bc", 2, 0, "?")]
        [TestCase("b", 3, 1, "")]
        [TestCase("", 2, 2, "")]
        [TestCase("xy", 2, 2, "xy")]
        [TestCase("bc\nbc", 4, 0, "\nbc")]
        public void TryGetEdit_FindsTheSmallestChangeInDocumentOffsets(string fieldText, int start, int oldLength, string newText)
        {
            var document = new CodeDocument("a\nbc\nd");
            var window = new TextWindow();

            window.Set(document, 1, 1);

            Assert.IsTrue(window.TryGetEdit(fieldText, out TextChange change));
            Assert.AreEqual(start, change.Start);
            Assert.AreEqual(oldLength, change.OldLength);
            Assert.AreEqual(newText, change.NewText);
        }

        [Test]
        public void TryGetEdit_AppliedToTheDocumentGivesTheFieldText()
        {
            var random = new Random(99);

            for (var round = 0; round < 200; round++)
            {
                var document = new CodeDocument("head\nabcabc\nabab\nccc\ntail");
                var window = new TextWindow();

                window.Set(document, 1, 3);

                var edited = new StringBuilder(window.Text);
                int at = random.Next(edited.Length + 1);
                int remove = random.Next(Math.Min(4, edited.Length - at) + 1);

                edited.Remove(at, remove);
                edited.Insert(at, new string((char)('a' + random.Next(3)), random.Next(3)));

                string fieldText = edited.ToString();

                if (window.TryGetEdit(fieldText, out TextChange change)) document.Apply(change);

                Assert.AreEqual("head\n" + fieldText + "\ntail", document.GetText());
            }
        }

        [Test]
        public void Plan_ShowsASmallDocumentWhole()
        {
            bool move = TextWindow.Plan(100, 40, 60, 50, null, out int first, out int last);

            Assert.IsTrue(move);
            Assert.AreEqual(0, first);
            Assert.AreEqual(99, last);
        }

        [Test]
        public void Plan_TakesTheScreenPlusAMarginEachSide()
        {
            bool move = TextWindow.Plan(10000, 500, 530, 60, null, out int first, out int last);

            Assert.IsTrue(move);
            Assert.AreEqual(440, first);
            Assert.AreEqual(590, last);
        }

        [Test]
        public void Plan_StopsAtTheEndsOfTheDocument()
        {
            TextWindow.Plan(10000, 0, 30, 60, null, out int first, out int last);

            Assert.AreEqual(0, first);
            Assert.AreEqual(90, last);

            TextWindow.Plan(10000, 9969, 9999, 60, null, out first, out last);

            Assert.AreEqual(9909, first);
            Assert.AreEqual(9999, last);
        }

        [Test]
        public void Plan_KeepsTheWindowWhileTheScreenIsWellInsideIt()
        {
            CodeDocument document = Lines(10000);
            var window = new TextWindow();

            window.Set(document, 440, 590);

            // Half a margin (30 lines) of slack: the screen may move 30 lines either way.
            Assert.IsFalse(TextWindow.Plan(10000, 530, 560, 60, window, out int first, out int last));
            Assert.AreEqual(440, first);
            Assert.AreEqual(590, last);

            Assert.IsFalse(TextWindow.Plan(10000, 470, 500, 60, window, out _, out _));
        }

        [Test]
        public void Plan_MovesTheWindowOnceTheScreenNearsItsEdge()
        {
            CodeDocument document = Lines(10000);
            var window = new TextWindow();

            window.Set(document, 440, 590);

            Assert.IsTrue(TextWindow.Plan(10000, 531, 561, 60, window, out int first, out int last));
            Assert.AreEqual(471, first);
            Assert.AreEqual(621, last);
        }

        [Test]
        public void Plan_ShrinksAWindowThatHasGrownTooLarge()
        {
            CodeDocument document = Lines(10000);
            var window = new TextWindow();

            // Typing many lines grows the window in place. Past three margins over the screen
            // it is cut back down, or every keystroke would pay for the extra lines.
            window.Set(document, 440, 800);

            Assert.IsTrue(TextWindow.Plan(10000, 500, 530, 60, window, out int first, out int last));
            Assert.AreEqual(440, first);
            Assert.AreEqual(590, last);
        }

        [Test]
        public void Plan_ReportsNoMoveForAWholeDocumentAlreadyShown()
        {
            CodeDocument document = Lines(50);
            var window = new TextWindow();

            window.Set(document, 0, 49);

            Assert.IsFalse(TextWindow.Plan(50, 10, 40, 60, window, out _, out _));
        }

        private static CodeDocument Lines(int count)
        {
            var builder = new StringBuilder();

            for (var i = 0; i < count; i++)
            {
                if (i > 0) builder.Append('\n');

                builder.Append(i);
            }

            return new CodeDocument(builder.ToString());
        }

        #endregion
    }
}
