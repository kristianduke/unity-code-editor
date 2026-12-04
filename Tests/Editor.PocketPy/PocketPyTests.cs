using System;
using System.Collections.Generic;
using System.Threading;
using Hitbox.Code.Python.PocketPy;
using Hitbox.Python;
using NUnit.Framework;

namespace Hitbox.Code.Tests
{
    /// <summary>
    /// The bridge to the real interpreter: compiling for mistakes, running a script, and a
    /// console session. These run Python; nothing here is faked.
    /// </summary>
    public sealed class PocketPyTests
    {
        #region Fields

        private readonly List<PocketPyReplSession> _sessions = new List<PocketPyReplSession>();

        private Func<long, bool> _tickBefore;

        #endregion

        #region Methods

        [SetUp]
        public void SetUp()
        {
            // The Editor has its own, for its progress bar. It is put back afterwards.
            _tickBefore = PocketPyServices.Tick;

            PocketPyServices.Tick = null;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (PocketPyReplSession session in _sessions) session.Dispose();

            _sessions.Clear();

            PocketPyServices.Tick = _tickBefore;
        }

        [Test]
        public void Diagnostics_ValidPython_FindsNothing()
        {
            Assert.AreEqual(0, Check("def f(x):\n    return x + 1\n\nprint(f(2))\n").Count);
            Assert.AreEqual(0, Check(string.Empty).Count);
        }

        [Test]
        public void Diagnostics_AMistakeOnlyTheCompilerSees_IsMarkedOnItsLine()
        {
            const string text = "x = 1\ny = = 2\nz = 3\n";
            List<CodeDiagnostic> found = Check(text);

            Assert.AreEqual(1, found.Count);
            Assert.AreEqual("y = = 2", text.Substring(found[0].Span.Start, found[0].Span.Length));
            Assert.AreEqual(DiagnosticSeverity.Error, found[0].Severity);
            Assert.AreEqual(PocketPyDiagnostics.SourceName, found[0].Source);
            StringAssert.Contains("SyntaxError", found[0].Message);
        }

        [Test]
        public void Diagnostics_MarkTheLineWithoutItsIndentation()
        {
            const string text = "x = 1\nif x:\n    y = = 2  \n";
            List<CodeDiagnostic> found = Check(text);

            Assert.AreEqual(1, found.Count);
            Assert.AreEqual("y = = 2", text.Substring(found[0].Span.Start, found[0].Span.Length));
        }

        [Test]
        public void Diagnostics_StayQuiet_WhenTheLexicalChecksAlreadyFoundTheMistake()
        {
            // An unclosed bracket: reported, with its exact place, by the checks that need no
            // interpreter. The compiler would only say "line 3" about the same thing.
            Assert.AreEqual(0, Check("x = (1,\ny = 2\nz = 3\n").Count);
        }

        [Test]
        public void Diagnostics_SurviveTheInterpreterBeingShutDown()
        {
            Assert.AreEqual(1, Check("x = = 1\n").Count);

            // What a script recompile and a Play mode change do to every VM.
            PythonRuntime.Shutdown();

            Assert.AreEqual(1, Check("x = = 1\n").Count);
        }

        [Test]
        public void Executor_GivesWhatTheScriptPrints()
        {
            var sink = new Sink();
            ExecutionResult result = new PocketPyExecutor(Trusted).Execute("print('one')\nfor i in range(2):\n    print(i)\n", "a.py", sink);

            Assert.IsTrue(result.Succeeded, result.ErrorMessage);
            CollectionAssert.AreEqual(new[] { "Out:one", "Out:0", "Out:1" }, sink.Lines);
        }

        [Test]
        public void Executor_ReportsAnError_WithItsLine()
        {
            var sink = new Sink();
            ExecutionResult result = new PocketPyExecutor(Trusted).Execute("print('before')\n\nprint(missing)\n", "a.py", sink);

            Assert.IsFalse(result.Succeeded);
            Assert.IsFalse(result.Cancelled);
            Assert.AreEqual("NameError", result.ErrorType);
            Assert.AreEqual(2, result.ErrorLine);
            StringAssert.Contains("a.py", result.Traceback);
            CollectionAssert.AreEqual(new[] { "Out:before" }, sink.Lines);
        }

        [Test]
        public void Executor_ReportsASyntaxError()
        {
            ExecutionResult result = new PocketPyExecutor(Trusted).Execute("x = 1\ny = = 2\n", "a.py", new Sink());

            Assert.IsFalse(result.Succeeded);
            Assert.AreEqual("SyntaxError", result.ErrorType);
            Assert.AreEqual(1, result.ErrorLine);
        }

        [Test]
        public void Executor_EachRunStartsFromNothing()
        {
            var executor = new PocketPyExecutor(Trusted);

            Assert.IsTrue(executor.Execute("leftover = 1\n", "a.py", null).Succeeded);

            ExecutionResult second = executor.Execute("print(leftover)\n", "a.py", null);

            Assert.AreEqual("NameError", second.ErrorType);
        }

        [Test]
        public void Executor_AScriptThatNeverEnds_IsStoppedByTheTick()
        {
            long seen = 0;

            PocketPyServices.Tick = elapsed =>
            {
                seen = elapsed;
                return true;
            };

            ExecutionResult result = new PocketPyExecutor(Trusted).Execute("while True:\n    pass\n", "a.py", null);

            Assert.IsFalse(result.Succeeded);
            Assert.IsTrue(result.Cancelled);
            Assert.GreaterOrEqual(seen, 0);
        }

        [Test]
        public void Executor_AScriptThatNeverEnds_IsStoppedByItsTimeLimit()
        {
            ExecutionResult result = new PocketPyExecutor(() =>
            {
                PythonVMOptions options = PythonVMOptions.Sandboxed();

                options.Limits.CallBudgetMs = 150;

                return options;
            }).Execute("while True:\n    pass\n", "a.py", null);

            Assert.IsTrue(result.Cancelled);
            StringAssert.Contains("longer than it is allowed", result.ErrorMessage);
        }

        [Test]
        public void Executor_RunFinished_IsRaisedHoweverTheRunEnds()
        {
            var finished = 0;

            void OnFinished() => finished++;

            PocketPyServices.RunFinished += OnFinished;

            try
            {
                var executor = new PocketPyExecutor(Trusted);

                executor.Execute("x = 1\n", "a.py", null);
                executor.Execute("raise ValueError('no')\n", "a.py", null);
            }
            finally
            {
                PocketPyServices.RunFinished -= OnFinished;
            }

            Assert.AreEqual(2, finished);
        }

        [Test]
        public void Console_RemembersVariables_AndPrintsTheValueOfAnExpression()
        {
            PocketPyReplSession session = Session();
            var sink = new Sink();

            Assert.IsTrue(session.Submit("x = 20", sink).Succeeded);
            Assert.IsTrue(session.Submit("x + 1", sink).Succeeded);
            Assert.IsTrue(session.Submit("print('hi')", sink).Succeeded);

            CollectionAssert.AreEqual(new[] { "Out:21", "Out:hi" }, sink.Lines);
        }

        [Test]
        public void Console_RunsABlockEnteredOverSeveralLines()
        {
            PocketPyReplSession session = Session();
            var sink = new Sink();

            Assert.AreEqual(ReplInputState.Incomplete, session.CheckInput("def twice(n):"));
            Assert.AreEqual(ReplInputState.Incomplete, session.CheckInput("def twice(n):\n    return n * 2"));
            Assert.AreEqual(ReplInputState.Complete, session.CheckInput("def twice(n):\n    return n * 2\n"));

            Assert.IsTrue(session.Submit("def twice(n):\n    return n * 2\n", sink).Succeeded);
            Assert.IsTrue(session.Submit("twice(21)", sink).Succeeded);

            CollectionAssert.AreEqual(new[] { "Out:42" }, sink.Lines);
        }

        [Test]
        public void Console_RunsSeveralStatementsPastedTogether()
        {
            PocketPyReplSession session = Session();
            var sink = new Sink();

            Assert.IsTrue(session.Submit("a = 1\nb = 2\nprint(a + b)", sink).Succeeded);

            CollectionAssert.AreEqual(new[] { "Out:3" }, sink.Lines);
        }

        [Test]
        public void Console_AnError_DoesNotEndTheSession()
        {
            PocketPyReplSession session = Session();
            var sink = new Sink();

            session.Submit("kept = 5", sink);

            ExecutionResult failed = session.Submit("1 / 0", sink);

            Assert.IsFalse(failed.Succeeded);
            Assert.AreEqual("ZeroDivisionError", failed.ErrorType);
            Assert.IsNotNull(failed.Traceback);

            ExecutionResult syntax = session.Submit("x = = 1", sink);

            Assert.AreEqual("SyntaxError", syntax.ErrorType);

            Assert.IsTrue(session.Submit("kept", sink).Succeeded);
            CollectionAssert.AreEqual(new[] { "Out:5" }, sink.Lines);
        }

        [Test]
        public void Console_Reset_ForgetsEverything()
        {
            PocketPyReplSession session = Session();
            var sink = new Sink();

            session.Submit("gone = 1", sink);
            session.Reset();

            Assert.AreEqual("NameError", session.Submit("gone", sink).ErrorType);
            Assert.AreEqual(0, sink.Lines.Count);
        }

        [Test]
        public void Console_AfterTheInterpreterWasShutDown_StartsAgainAndSaysSo()
        {
            PocketPyReplSession session = Session();
            var sink = new Sink();

            session.Submit("lost = 1", sink);

            PythonRuntime.Shutdown();

            ExecutionResult result = session.Submit("lost", sink);

            Assert.AreEqual("NameError", result.ErrorType);
            Assert.AreEqual(1, sink.Lines.Count);
            StringAssert.StartsWith("Echo:#", sink.Lines[0]);

            // Said once, not before every statement from then on.
            Assert.IsTrue(session.Submit("1 + 1", sink).Succeeded);
            CollectionAssert.AreEqual(new[] { sink.Lines[0], "Out:2" }, sink.Lines);
        }

        [Test]
        public void Console_AStatementThatNeverEnds_IsStoppedByTheTick_AndTheSessionGoesOn()
        {
            PocketPyReplSession session = Session();
            var sink = new Sink();

            session.Submit("n = 7", sink);

            PocketPyServices.Tick = elapsed => true;

            ExecutionResult stopped = session.Submit("while True:\n    pass\n", sink);

            PocketPyServices.Tick = null;

            Assert.IsTrue(stopped.Cancelled);
            Assert.IsTrue(session.Submit("n", sink).Succeeded);
            CollectionAssert.AreEqual(new[] { "Out:7" }, sink.Lines);
        }

        [Test]
        public void Console_ListsItsOwnNames_AndTheMembersOfOne()
        {
            PocketPyReplSession session = Session();
            var names = new List<string>();

            // Nothing has been run, so there is no interpreter to ask yet.
            Assert.IsFalse(session.IsIdle);
            Assert.IsFalse(session.TryListNames(null, names));

            session.Submit("alpha = 1\nimport math", new Sink());

            Assert.IsTrue(session.IsIdle);
            Assert.IsTrue(session.TryListNames(null, names));
            CollectionAssert.Contains(names, "alpha");
            CollectionAssert.Contains(names, "math");

            names.Clear();

            Assert.IsTrue(session.TryListNames("math", names));
            CollectionAssert.Contains(names, "sqrt");

            Assert.IsFalse(session.TryListNames("no_such_name", names));
            Assert.IsFalse(session.TryListNames("math.sqrt(4)", names));
        }

        [Test]
        public void DottedNames_AreNamesAndDotsAndNothingElse()
        {
            Assert.IsTrue(PocketPyReplSession.IsDottedName("a"));
            Assert.IsTrue(PocketPyReplSession.IsDottedName("_a1.b_2.c"));

            Assert.IsFalse(PocketPyReplSession.IsDottedName(null));
            Assert.IsFalse(PocketPyReplSession.IsDottedName(string.Empty));
            Assert.IsFalse(PocketPyReplSession.IsDottedName("1a"));
            Assert.IsFalse(PocketPyReplSession.IsDottedName("a..b"));
            Assert.IsFalse(PocketPyReplSession.IsDottedName(".a"));
            Assert.IsFalse(PocketPyReplSession.IsDottedName("a."));
            Assert.IsFalse(PocketPyReplSession.IsDottedName("a.1"));
            Assert.IsFalse(PocketPyReplSession.IsDottedName("f()"));
            Assert.IsFalse(PocketPyReplSession.IsDottedName("a b"));
            Assert.IsFalse(PocketPyReplSession.IsDottedName("a[0]"));
        }

        [Test]
        public void Completion_OffersWhatTheSessionHolds()
        {
            PocketPyReplSession session = Session();
            var provider = new PocketPyCompletionProvider(session);

            Assert.IsFalse(provider.IsTrigger('.'));
            Assert.AreEqual(0, Complete(provider, "al").Count);

            session.Submit("alpha = 1\nimport math", new Sink());

            Assert.IsTrue(provider.IsTrigger('.'));
            Assert.IsFalse(provider.IsTrigger('('));

            CollectionAssert.Contains(Labels(Complete(provider, "al")), "alpha");
            CollectionAssert.Contains(Labels(Complete(provider, "x = math.sq")), "sqrt");
            CollectionAssert.Contains(Labels(Complete(provider, "math.")), "pi");
            CollectionAssert.DoesNotContain(Labels(Complete(provider, "math.")), "alpha");

            // Only names are looked up: nothing that would have to be run.
            Assert.AreEqual(0, Complete(provider, "math.sqrt(4).").Count);
            Assert.AreEqual(0, Complete(provider, "'text'.").Count);
            Assert.AreEqual(0, Complete(provider, "1.").Count);
            Assert.AreEqual(0, Complete(provider, "missing.").Count);
        }

        [Test]
        public void Options_AreTrustedInEditorPanels_AndRestrictedElsewhere()
        {
            var document = new CodeDocument("x");

            Assert.IsFalse(PocketPyServices.DefaultOptions(new CodeSessionContext(document, null, true)).Restricted);
            Assert.IsTrue(PocketPyServices.DefaultOptions(new CodeSessionContext(document, null, false)).Restricted);
            Assert.IsTrue(PocketPyServices.DefaultOptions(null).Restricted);
        }

        [Test]
        public void ThePythonLanguage_OffersTheInterpretersServices()
        {
            var document = new CodeDocument("x = 1", "python");

            using (ICodeLanguageSession session = CodeLanguageRegistry.CreateSession("python", new CodeSessionContext(document, null, true)))
            {
                Assert.IsInstanceOf<PocketPyExecutor>(session.GetService<IScriptExecutor>());
                Assert.IsInstanceOf<PocketPyReplSession>(session.GetService<IReplSession>());
                Assert.IsInstanceOf<PocketPyExecutor>(session.GetService<IDebuggableExecutor>());

                var compiler = false;

                foreach (IDiagnosticProvider provider in session.GetServices<IDiagnosticProvider>())
                {
                    if (provider is PocketPyDiagnostics) compiler = true;
                }

                Assert.IsTrue(compiler);
            }
        }

        [Test]
        public void Debugging_StopsAtBreakpoints_StepsAndShowsVariables()
        {
            var executor = new PocketPyExecutor(Trusted);
            var sink = new Sink();
            const string source = "def double(n):\n    r = n * 2\n    return r\nx = double(4)\nprint(x)\n";

            using (IDebugSession session = executor.StartDebugging(source, "debug.py", sink, new DebugOptions { Breakpoints = new[] { 1 } }))
            {
                var changes = 0;

                session.Changed += _ => changes++;

                Assert.AreEqual(DebugState.Running, session.State);
                Assert.AreEqual(-1, session.CurrentLine);

                session.Update(0f);

                Assert.AreEqual(DebugState.Paused, session.State);
                Assert.AreEqual(1, session.CurrentLine);
                Assert.AreEqual("Breakpoint", session.StopReason);
                Assert.Greater(changes, 0);

                IReadOnlyList<DebugFrame> stack = session.GetCallStack(true);

                Assert.AreEqual(2, stack.Count);
                Assert.AreEqual("double", stack[0].Function);
                Assert.AreEqual(1, stack[0].Line);
                Assert.AreEqual(3, stack[1].Line);
                Assert.AreEqual("n", stack[0].Variables[0].Name);
                Assert.AreEqual("4", stack[0].Variables[0].Value);

                session.StepOut();
                session.Update(0f);

                Assert.AreEqual(3, session.CurrentLine);
                Assert.AreEqual("Step", session.StopReason);

                session.SetBreakpoints(new int[0]);
                session.Continue();
                session.Update(0f);

                Assert.AreEqual(DebugState.Ended, session.State);
                Assert.IsTrue(session.Result.Succeeded);
                CollectionAssert.Contains(sink.Lines, "Out:8");
            }
        }

        [Test]
        public void Debugging_ASyntaxError_EndsAtOnce_AndAnErrorIsTheResult()
        {
            var executor = new PocketPyExecutor(Trusted);

            using (IDebugSession broken = executor.StartDebugging("x = (1\n", "broken.py", null, null))
            {
                Assert.AreEqual(DebugState.Ended, broken.State);
                Assert.IsFalse(broken.Result.Succeeded);
                Assert.AreEqual("SyntaxError", broken.Result.ErrorType);
            }

            using (IDebugSession failing = executor.StartDebugging("a = 1\nraise ValueError('no')\n", "fail.py", null, new DebugOptions { LinesPerSecond = 1 }))
            {
                failing.Update(1f);
                Assert.AreEqual(DebugState.Running, failing.State);
                Assert.AreEqual(1, failing.CurrentLine);

                failing.Pause();
                Assert.AreEqual(DebugState.Paused, failing.State);

                failing.Continue();
                failing.Update(1f);
                Assert.AreEqual(DebugState.Ended, failing.State);
                Assert.AreEqual("ValueError", failing.Result.ErrorType);
                Assert.AreEqual(1, failing.Result.ErrorLine);
            }
        }

        private static List<CompletionItem> Complete(PocketPyCompletionProvider provider, string text)
        {
            var output = new List<CompletionItem>();

            provider.GetCompletions(new CodeDocument(text, "python").Snapshot(), text.Length, output, CancellationToken.None);

            return output;
        }

        private static List<string> Labels(List<CompletionItem> items)
        {
            var labels = new List<string>();

            foreach (CompletionItem item in items) labels.Add(item.Label);

            return labels;
        }

        private static List<CodeDiagnostic> Check(string text)
        {
            var output = new List<CodeDiagnostic>();

            new PocketPyDiagnostics("check.py").Analyze(new CodeDocument(text, "python").Snapshot(), output, CancellationToken.None);

            return output;
        }

        private PocketPyReplSession Session()
        {
            var session = new PocketPyReplSession(Trusted);

            _sessions.Add(session);

            return session;
        }

        private static PythonVMOptions Trusted()
        {
            return PythonVMOptions.Trusted;
        }

        #endregion

        #region Types

        private sealed class Sink : IExecutionSink
        {
            public readonly List<string> Lines = new List<string>();

            public void Write(OutputStream stream, string text)
            {
                Lines.Add(stream + ":" + text);
            }
        }

        #endregion
    }
}
