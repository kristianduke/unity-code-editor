using System.Collections.Generic;
using NUnit.Framework;

namespace Hitbox.Code.Tests
{
    /// <summary>
    /// The console's bookkeeping: what it keeps of the output, what it remembers of the
    /// input, and what it hands to a session. Nothing here needs a panel.
    /// </summary>
    public sealed class CodeConsoleElementTests
    {
        #region Methods

        [Test]
        public void Write_KeepsLinesInOrder_AndSplitsTextWithLineBreaks()
        {
            var console = new CodeConsoleElement();

            console.Write(OutputStream.Out, "one");
            console.Write(OutputStream.Error, "two\nthree\r\nfour");
            console.Write(OutputStream.Out, null);

            Assert.AreEqual(4, console.LineCount);
            Assert.AreEqual("one\ntwo\nthree\nfour", console.GetTranscript());
        }

        [Test]
        public void Write_PastTheLimit_DropsTheOldestLines()
        {
            var console = new CodeConsoleElement { MaxLines = 100 };

            for (var i = 0; i < 1000; i++) console.Write(OutputStream.Out, "line " + i);

            Assert.LessOrEqual(console.LineCount, 100);
            Assert.Greater(console.LineCount, 40);
            StringAssert.EndsWith("line 999", console.GetTranscript());
            StringAssert.DoesNotContain("line 0\n", console.GetTranscript());
        }

        [Test]
        public void ClearOutput_EmptiesTheOutput_ButNotTheHistory()
        {
            var console = new CodeConsoleElement { Session = new FakeSession() };

            console.Submit("a = 1");
            console.ClearOutput();

            Assert.AreEqual(0, console.LineCount);
            Assert.AreEqual(string.Empty, console.GetTranscript());
            Assert.AreEqual(1, console.History.Count);
        }

        [Test]
        public void Submit_EchoesTheInputAfterThePrompts_ThenWhatItPrinted()
        {
            var session = new FakeSession();
            var console = new CodeConsoleElement { Session = session };

            session.Prints = "printed";
            console.Submit("def f():\n    return 1\n");

            // Trailing line breaks are not part of what was entered.
            Assert.AreEqual("def f():\n    return 1", session.Submitted[0]);
            Assert.AreEqual(">> def f():\n..     return 1\nprinted", console.GetTranscript());
        }

        [Test]
        public void Submit_AFailure_IsWrittenAsItsTraceback_OrItsNameAndMessage()
        {
            var session = new FakeSession();
            var console = new CodeConsoleElement { Session = session };

            session.Result = ExecutionResult.Failure("NameError", "name 'x' is not defined", "Traceback:\n  line 1\nNameError: name 'x' is not defined");
            console.Submit("x");

            StringAssert.EndsWith("Traceback:\n  line 1\nNameError: name 'x' is not defined", console.GetTranscript());

            console.ClearOutput();
            session.Result = ExecutionResult.Failure("ValueError", "no");
            console.Submit("y");

            Assert.AreEqual(">> y\nValueError: no", console.GetTranscript());

            console.ClearOutput();
            session.Result = ExecutionResult.Stopped("ScriptKilled", "The script was stopped.");
            console.Submit("z");

            Assert.AreEqual(">> z\nThe script was stopped.", console.GetTranscript());
        }

        [Test]
        public void Submit_RaisesSubmitted_WithTheInputAndTheResult()
        {
            var session = new FakeSession { Result = ExecutionResult.Failure("E", "m") };
            var console = new CodeConsoleElement { Session = session };

            string seenSource = null;
            var seenSucceeded = true;

            console.Submitted += (source, result) =>
            {
                seenSource = source;
                seenSucceeded = result.Succeeded;
            };

            console.Submit("boom");

            Assert.AreEqual("boom", seenSource);
            Assert.IsFalse(seenSucceeded);
        }

        [Test]
        public void Submit_WithNothingToRunIn_SaysSo()
        {
            var console = new CodeConsoleElement();

            ExecutionResult result = console.Submit("x = 1");

            Assert.IsFalse(result.Succeeded);
            Assert.AreEqual(2, console.LineCount);
        }

        [Test]
        public void Submit_ASessionThatThrows_IsReportedAndTheConsoleGoesOn()
        {
            var session = new FakeSession { Throws = true };
            var console = new CodeConsoleElement { Session = session };

            ExecutionResult result = console.Submit("x");

            Assert.IsFalse(result.Succeeded);
            Assert.IsFalse(console.IsRunning);

            session.Throws = false;

            Assert.IsTrue(console.Submit("y").Succeeded);
        }

        [Test]
        public void History_RemembersInputs_ButNotBlankOnesOrRepeats()
        {
            var console = new CodeConsoleElement { Session = new FakeSession() };

            console.Submit("a");
            console.Submit("a");
            console.Submit("   ");
            console.Submit("b");
            console.Submit("a");

            CollectionAssert.AreEqual(new[] { "a", "b", "a" }, console.History);
        }

        [Test]
        public void History_IsTrimmedToItsLimit_KeepingTheNewest()
        {
            var console = new CodeConsoleElement { Session = new FakeSession(), MaxHistory = 3 };

            for (var i = 0; i < 6; i++) console.Submit("input " + i);

            CollectionAssert.AreEqual(new[] { "input 3", "input 4", "input 5" }, console.History);

            console.SetHistory(new[] { "x", null, string.Empty, "y" });

            CollectionAssert.AreEqual(new[] { "x", "y" }, console.History);

            console.SetHistory(null);

            Assert.AreEqual(0, console.History.Count);
        }

        [Test]
        public void ResetSession_ResetsTheSession_AndSaysSo()
        {
            var session = new FakeSession();
            var console = new CodeConsoleElement { Session = session };

            console.ResetSession();

            Assert.AreEqual(1, session.Resets);
            Assert.AreEqual(1, console.LineCount);
        }

        [Test]
        public void Report_ASuccess_WritesNothing()
        {
            var console = new CodeConsoleElement();

            console.Report(ExecutionResult.Success());

            Assert.AreEqual(0, console.LineCount);
        }

        #endregion

        #region Types

        private sealed class FakeSession : IReplSession
        {
            public readonly List<string> Submitted = new List<string>();

            public ExecutionResult Result = ExecutionResult.Success();
            public string Prints;
            public bool Throws;
            public int Resets;

            public string Prompt => ">> ";

            public string ContinuationPrompt => ".. ";

            public ReplInputState CheckInput(string pending)
            {
                return ReplInputState.Complete;
            }

            public ExecutionResult Submit(string source, IExecutionSink sink)
            {
                if (Throws) throw new System.InvalidOperationException("session broke");

                Submitted.Add(source);

                if (Prints != null) sink.Write(OutputStream.Out, Prints);

                return Result;
            }

            public void RequestCancel()
            {
            }

            public void Reset()
            {
                Resets++;
            }

            public void Dispose()
            {
            }
        }

        #endregion
    }
}
