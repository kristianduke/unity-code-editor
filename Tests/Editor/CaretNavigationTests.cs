using NUnit.Framework;

namespace Hitbox.Code.Tests
{
    public sealed class CaretNavigationTests
    {
        #region Fields

        // U+1F600, which UTF-16 stores as two characters.
        private const string Emoji = "😀";

        #endregion

        #region Methods

        [Test]
        public void LeftAndRight_StopAtTheEndsOfTheText()
        {
            var document = new CodeDocument("ab");

            Assert.AreEqual(0, CaretNavigation.Left(document, 0));
            Assert.AreEqual(1, CaretNavigation.Left(document, 2));
            Assert.AreEqual(2, CaretNavigation.Right(document, 2));
            Assert.AreEqual(1, CaretNavigation.Right(document, 0));
        }

        [Test]
        public void LeftAndRight_CrossALineBreak()
        {
            var document = new CodeDocument("a\nb");

            Assert.AreEqual(2, CaretNavigation.Right(document, 1));
            Assert.AreEqual(1, CaretNavigation.Left(document, 2));
        }

        [Test]
        public void LeftAndRight_TreatASurrogatePairAsOneCharacter()
        {
            var document = new CodeDocument("a" + Emoji + "b");

            Assert.AreEqual(3, CaretNavigation.Right(document, 1));
            Assert.AreEqual(1, CaretNavigation.Left(document, 3));
        }

        [Test]
        public void Vertical_KeepsItsColumnAcrossAShortLine()
        {
            var document = new CodeDocument("abcdef\nab\nabcdef");
            int column = -1;

            int offset = CaretNavigation.Vertical(document, 5, 1, ref column);

            Assert.AreEqual(new LinePosition(1, 2), document.GetPosition(offset));

            offset = CaretNavigation.Vertical(document, offset, 1, ref column);

            Assert.AreEqual(new LinePosition(2, 5), document.GetPosition(offset));
        }

        [Test]
        public void Vertical_PastTheFirstOrLastLineGoesToTheEndOfTheText()
        {
            var document = new CodeDocument("abc\ndef");
            int column = -1;

            Assert.AreEqual(0, CaretNavigation.Vertical(document, 2, -1, ref column));

            column = -1;

            Assert.AreEqual(7, CaretNavigation.Vertical(document, 5, 1, ref column));
        }

        [Test]
        public void Vertical_CanMoveManyLinesAtOnce()
        {
            var document = new CodeDocument("a\nb\nc\nd\ne");
            int column = -1;

            int offset = CaretNavigation.Vertical(document, 1, 3, ref column);

            Assert.AreEqual(new LinePosition(3, 1), document.GetPosition(offset));
        }

        [Test]
        public void Vertical_NeverLandsInsideASurrogatePair()
        {
            var document = new CodeDocument("ab\n" + Emoji);
            int column = -1;

            int offset = CaretNavigation.Vertical(document, 1, 1, ref column);

            Assert.AreEqual(3, offset);
        }

        [Test]
        public void LineStartAndLineEnd_StayOnTheLine()
        {
            var document = new CodeDocument("ab\ncde\n");

            Assert.AreEqual(3, CaretNavigation.LineStart(document, 5));
            Assert.AreEqual(6, CaretNavigation.LineEnd(document, 4));
            Assert.AreEqual(7, CaretNavigation.LineStart(document, 7));
            Assert.AreEqual(7, CaretNavigation.LineEnd(document, 7));
        }

        [TestCase(0, 3)]
        [TestCase(1, 3)]
        [TestCase(3, 7)]
        [TestCase(4, 7)]
        [TestCase(7, 8)]
        [TestCase(8, 11)]
        [TestCase(11, 11)]
        public void WordRight_StopsAfterEachRunOfLikeCharacters(int from, int expected)
        {
            var document = new CodeDocument("foo bar(baz");

            Assert.AreEqual(expected, CaretNavigation.WordRight(document, from));
        }

        [TestCase(11, 8)]
        [TestCase(8, 7)]
        [TestCase(7, 4)]
        [TestCase(4, 0)]
        [TestCase(2, 0)]
        [TestCase(0, 0)]
        public void WordLeft_StopsBeforeEachRunOfLikeCharacters(int from, int expected)
        {
            var document = new CodeDocument("foo bar(baz");

            Assert.AreEqual(expected, CaretNavigation.WordLeft(document, from));
        }

        [Test]
        public void WordMoves_TreatUnderscoresAndDigitsAsPartOfAWord()
        {
            var document = new CodeDocument("my_var2 = 1");

            Assert.AreEqual(7, CaretNavigation.WordRight(document, 0));
            Assert.AreEqual(0, CaretNavigation.WordLeft(document, 7));
        }

        [Test]
        public void WordMoves_CrossLineBreaksAsSpace()
        {
            var document = new CodeDocument("a\n  b");

            Assert.AreEqual(5, CaretNavigation.WordRight(document, 1));
            Assert.AreEqual(0, CaretNavigation.WordLeft(document, 4));
        }

        #endregion
    }
}
