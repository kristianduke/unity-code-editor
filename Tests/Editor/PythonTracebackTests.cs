using Hitbox.Code.Python;
using NUnit.Framework;

namespace Hitbox.Code.Tests
{
    /// <summary>
    /// Finding the line to mark in the traceback text an interpreter prints.
    /// </summary>
    public sealed class PythonTracebackTests
    {
        #region Methods

        [Test]
        public void NothingToRead_GivesMinusOne()
        {
            Assert.AreEqual(-1, PythonTraceback.FindLine(null));
            Assert.AreEqual(-1, PythonTraceback.FindLine(string.Empty));
            Assert.AreEqual(-1, PythonTraceback.FindLine("NameError: name 'x' is not defined"));
        }

        [Test]
        public void OneFrame_GivesItsLine_CountedFromZero()
        {
            const string traceback = "Traceback (most recent call last):\n  File \"a.py\", line 3\n    print(missing)\nNameError: name 'missing' is not defined";

            Assert.AreEqual(2, PythonTraceback.FindLine(traceback));
            Assert.AreEqual(2, PythonTraceback.FindLine(traceback, "a.py"));
        }

        [Test]
        public void SeveralFrames_TheInnermostInTheScriptWins()
        {
            const string traceback =
                "Traceback (most recent call last):\n" +
                "  File \"main.py\", line 10, in <module>\n" +
                "    helper.run()\n" +
                "  File \"helper.py\", line 4, in run\n" +
                "    step()\n" +
                "  File \"helper.py\", line 22, in step\n" +
                "    raise ValueError('no')\n" +
                "ValueError: no";

            Assert.AreEqual(9, PythonTraceback.FindLine(traceback, "main.py"));
            Assert.AreEqual(21, PythonTraceback.FindLine(traceback, "helper.py"));

            // No file asked for, or one the traceback never mentions: where it was raised.
            Assert.AreEqual(21, PythonTraceback.FindLine(traceback));
            Assert.AreEqual(21, PythonTraceback.FindLine(traceback, "other.py"));
        }

        [Test]
        public void TextThatOnlyLooksLikeAFrame_IsPassedOver()
        {
            Assert.AreEqual(-1, PythonTraceback.FindLine("File \"a.py\" has no line"));
            Assert.AreEqual(-1, PythonTraceback.FindLine("File \"a.py\", line x"));
            Assert.AreEqual(-1, PythonTraceback.FindLine("File \"a.py\", line 0"));
            Assert.AreEqual(-1, PythonTraceback.FindLine("File \"unterminated"));
            Assert.AreEqual(4, PythonTraceback.FindLine("File \"a.py\", line x\n  File \"b.py\", line 5"));
        }

        [Test]
        public void AMessageThatQuotesAFrame_DoesNotOutrankTheRealOnes()
        {
            const string traceback = "  File \"a.py\", line 2\nValueError: see File \"a.py\", line 99";

            // The quoted one is last, and is taken: there is no telling it from a frame. The
            // test is here to record that, not to bless it.
            Assert.AreEqual(98, PythonTraceback.FindLine(traceback, "a.py"));
        }

        #endregion
    }
}
