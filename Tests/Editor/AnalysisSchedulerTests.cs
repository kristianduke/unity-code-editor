using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Hitbox.Code.Tests
{
    public sealed class AnalysisSchedulerTests
    {
        #region Fields

        private long _now;
        private AnalysisScheduler _scheduler;

        #endregion

        #region Methods

        [SetUp]
        public void SetUp()
        {
            _now = 1000;
        }

        [TearDown]
        public void TearDown()
        {
            _scheduler?.Dispose();
            _scheduler = null;
        }

        [Test]
        public void TheFirstLook_DoesNotWait()
        {
            var document = new CodeDocument("abc def");
            var provider = new FakeProvider { DebounceMs = 500, Report = _ => new[] { Error(4, 3, "bad") } };

            Create(document, provider);
            _scheduler.Update();

            Assert.AreEqual(1, provider.Runs);
            Assert.AreEqual(1, _scheduler.Diagnostics.Count);
            Assert.AreEqual(new TextSpan(4, 3), _scheduler.Diagnostics[0].Span);
            Assert.IsTrue(_scheduler.IsIdle);
        }

        [Test]
        public void AfterAnEdit_AProviderWaitsForAsLongAsItAsked()
        {
            var document = new CodeDocument("abc");
            var provider = new FakeProvider { DebounceMs = 200 };

            Create(document, provider);
            _scheduler.Update();

            document.Apply(new TextChange(3, 0, "d"));

            _now += 199;
            _scheduler.Update();

            Assert.AreEqual(1, provider.Runs);
            Assert.IsFalse(_scheduler.IsIdle);

            _now += 1;
            _scheduler.Update();

            Assert.AreEqual(2, provider.Runs);
            Assert.IsTrue(_scheduler.IsIdle);
        }

        [Test]
        public void EveryEdit_StartsTheWaitAgain()
        {
            var document = new CodeDocument("abc");
            var provider = new FakeProvider { DebounceMs = 200 };

            Create(document, provider);
            _scheduler.Update();

            for (var i = 0; i < 5; i++)
            {
                document.Apply(new TextChange(0, 0, "x"));

                _now += 150;
                _scheduler.Update();
            }

            Assert.AreEqual(1, provider.Runs);

            _now += 50;
            _scheduler.Update();

            Assert.AreEqual(2, provider.Runs);
        }

        [Test]
        public void AnEdit_MovesWhatIsAlreadyKnown_WithoutWaitingForTheProvider()
        {
            var document = new CodeDocument("abc def");
            var provider = new FakeProvider { DebounceMs = 500, Report = _ => new[] { Error(4, 3, "bad") } };

            Create(document, provider);
            _scheduler.Update();

            var raised = 0;

            _scheduler.DiagnosticsChanged += _ => raised++;

            document.Apply(new TextChange(0, 0, "12"));

            Assert.AreEqual(new TextSpan(6, 3), _scheduler.Diagnostics[0].Span);
            Assert.AreEqual(1, provider.Runs);

            _scheduler.Update();

            Assert.AreEqual(1, raised);
        }

        [Test]
        public void DeletingTheTextADiagnosticIsAbout_RemovesIt()
        {
            var document = new CodeDocument("abc def ghi");
            var provider = new FakeProvider { DebounceMs = 500, Report = _ => new[] { Error(4, 3, "bad") } };

            Create(document, provider);
            _scheduler.Update();

            document.Apply(new TextChange(3, 5, string.Empty));

            Assert.AreEqual(0, _scheduler.Diagnostics.Count);
        }

        [TestCase(4, 3, 0, 0, "xx", 6, 3, TestName = "Shift_InsertBefore_Moves")]
        [TestCase(4, 3, 4, 0, "xx", 6, 3, TestName = "Shift_InsertAtStart_Moves")]
        [TestCase(4, 3, 5, 0, "xx", 4, 5, TestName = "Shift_InsertInside_Stretches")]
        [TestCase(4, 3, 7, 0, "xx", 4, 3, TestName = "Shift_InsertAtEnd_LeavesAlone")]
        [TestCase(4, 3, 9, 0, "xx", 4, 3, TestName = "Shift_InsertAfter_LeavesAlone")]
        [TestCase(4, 3, 0, 2, "", 2, 3, TestName = "Shift_DeleteBefore_Moves")]
        [TestCase(4, 3, 5, 1, "", 4, 2, TestName = "Shift_DeleteInside_Shrinks")]
        [TestCase(4, 3, 2, 3, "", 2, 2, TestName = "Shift_DeleteAcrossStart_KeepsTheRest")]
        [TestCase(4, 3, 6, 3, "", 4, 2, TestName = "Shift_DeleteAcrossEnd_KeepsTheRest")]
        [TestCase(4, 3, 2, 3, "zz", 4, 2, TestName = "Shift_ReplaceAcrossStart_StartsAfterTheNewText")]
        [TestCase(4, 0, 4, 0, "xx", 6, 0, TestName = "Shift_EmptySpan_MovesWithAnInsertAtIt")]
        public void Shift(int start, int length, int changeStart, int changeOld, string changeNew, int expectedStart, int expectedLength)
        {
            bool kept = AnalysisScheduler.TryShift(new TextSpan(start, length), new TextChange(changeStart, changeOld, changeNew), out TextSpan shifted);

            Assert.IsTrue(kept);
            Assert.AreEqual(new TextSpan(expectedStart, expectedLength), shifted);
        }

        [TestCase(4, 3, 4, 3, "", TestName = "Shift_DeleteExactly_Drops")]
        [TestCase(4, 3, 2, 8, "", TestName = "Shift_DeleteAround_Drops")]
        [TestCase(4, 3, 0, 20, "replacement", TestName = "Shift_ReplaceEverything_Drops")]
        public void Shift_Drops(int start, int length, int changeStart, int changeOld, string changeNew)
        {
            Assert.IsFalse(AnalysisScheduler.TryShift(new TextSpan(start, length), new TextChange(changeStart, changeOld, changeNew), out _));
        }

        [Test]
        public void ABackgroundProvider_AnswersThroughUpdate()
        {
            var document = new CodeDocument("abc");
            var provider = new FakeProvider { Thread = AnalysisThread.Background, Report = _ => new[] { Error(0, 1, "bad") } };

            Create(document, provider);

            Assert.IsTrue(_scheduler.Flush());
            Assert.AreEqual(1, _scheduler.Diagnostics.Count);
            Assert.AreNotEqual(Thread.CurrentThread.ManagedThreadId, provider.LastThreadId);
        }

        [Test]
        public void WithBackgroundThreadsOff_EverythingRunsOnTheCallingThread()
        {
            var document = new CodeDocument("abc");
            var provider = new FakeProvider { Thread = AnalysisThread.Background };

            Create(document, provider);
            _scheduler.UseBackgroundThreads = false;
            _scheduler.Update();

            Assert.AreEqual(1, provider.Runs);
            Assert.AreEqual(Thread.CurrentThread.ManagedThreadId, provider.LastThreadId);
        }

        [Test]
        public void AnAnswerAboutOldText_IsThrownAway_AndTheProviderRunsAgain()
        {
            var document = new CodeDocument("abc");

            using var gate = new ManualResetEventSlim(false);
            using var entered = new ManualResetEventSlim(false);

            var provider = new FakeProvider
            {
                Thread = AnalysisThread.Background,
                DebounceMs = 0,
                Report = snapshot =>
                {
                    // Only the first run is held up.
                    if (snapshot.Version == 0 || snapshot.Text == "abc")
                    {
                        entered.Set();
                        gate.Wait(5000);
                    }

                    return new[] { Error(0, 1, snapshot.Text) };
                }
            };

            Create(document, provider);
            _scheduler.Update();

            Assert.IsTrue(entered.Wait(5000), "The worker never started.");

            document.Apply(new TextChange(3, 0, "d"));

            // Due again already, but a provider is never entered twice at once.
            _scheduler.Update();

            Assert.AreEqual(1, provider.Runs);

            gate.Set();

            Assert.IsTrue(_scheduler.Flush());
            Assert.IsTrue(provider.SawCancellation, "The first run was not told the document had moved on.");
            Assert.AreEqual(2, provider.Runs);
            Assert.AreEqual(1, _scheduler.Diagnostics.Count);
            Assert.AreEqual("abcd", _scheduler.Diagnostics[0].Message);
        }

        [Test]
        public void AProviderThatThrows_IsReportedOnce_AndDoesNotStopTheOthers()
        {
            var document = new CodeDocument("abc");
            var broken = new FakeProvider { Report = _ => throw new InvalidOperationException("provider broke") };
            var working = new FakeProvider { Report = _ => new[] { Error(0, 1, "bad") } };

            LogAssert.Expect(LogType.Exception, new Regex("provider broke"));

            Create(document, broken, working);
            _scheduler.Update();
            _scheduler.Update();

            Assert.AreEqual(1, broken.Runs);
            Assert.AreEqual(1, _scheduler.Diagnostics.Count);
            Assert.IsTrue(_scheduler.IsIdle);

            // It gets another chance after the next edit, without a second report.
            document.Apply(new TextChange(0, 0, "x"));
            _scheduler.Update();

            Assert.AreEqual(2, broken.Runs);
        }

        [Test]
        public void Diagnostics_AreListedInDocumentOrder_WhoeverFoundThem()
        {
            var document = new CodeDocument("0123456789");
            var first = new FakeProvider { Report = _ => new[] { Error(8, 1, "c"), Error(2, 1, "a") } };
            var second = new FakeProvider { Report = _ => new[] { Error(5, 1, "b") } };

            Create(document, first, second);
            _scheduler.Update();

            Assert.AreEqual("a b c", string.Join(" ", Messages()));
        }

        [Test]
        public void SpansThatLeaveTheText_ArePulledBackIntoIt()
        {
            var document = new CodeDocument("abc");
            var provider = new FakeProvider { Report = _ => new[] { Error(2, 50, "long"), Error(90, 5, "far") } };

            Create(document, provider);
            _scheduler.Update();

            Assert.AreEqual(new TextSpan(2, 1), _scheduler.Diagnostics[0].Span);
            Assert.AreEqual(new TextSpan(3, 0), _scheduler.Diagnostics[1].Span);
        }

        [Test]
        public void PublishedDiagnostics_ReachTheDocumentTheyAreFor()
        {
            var document = new CodeDocument("abc def");
            var publisher = new FakePublisher();

            _scheduler = new AnalysisScheduler(document, null, new IDiagnosticPublisher[] { publisher }, "key", () => _now);

            publisher.Publish("other", new[] { Error(0, 1, "not mine") });

            Assert.AreEqual(0, _scheduler.Diagnostics.Count);

            publisher.Publish("key", new[] { Error(4, 3, "mine") });

            Assert.AreEqual("mine", string.Join(" ", Messages()));

            document.Apply(new TextChange(0, 0, "x"));

            Assert.AreEqual(new TextSpan(5, 3), _scheduler.Diagnostics[0].Span);

            publisher.Publish("key", new CodeDiagnostic[0]);

            Assert.AreEqual(0, _scheduler.Diagnostics.Count);
        }

        [Test]
        public void TheSameCodedMessageFromTwoSources_IsShownOncePerLine()
        {
            var document = new CodeDocument("int a = b;\nint c = d;\n");
            var publisher = new FakePublisher();
            var provider = new FakeProvider
            {
                DebounceMs = 0,
                Report = _ => new[]
                {
                    new CodeDiagnostic(new TextSpan(8, 1), DiagnosticSeverity.Error, "live", "CS0103", "roslyn"),
                    new CodeDiagnostic(new TextSpan(0, 3), DiagnosticSeverity.Error, "no code")
                }
            };

            _scheduler = new AnalysisScheduler(document, new IDiagnosticProvider[] { provider }, new IDiagnosticPublisher[] { publisher }, "key", () => _now);
            _scheduler.Update();

            publisher.Publish("key", new[]
            {
                new CodeDiagnostic(new TextSpan(8, 1), DiagnosticSeverity.Error, "saved", "CS0103", "compiler"),
                new CodeDiagnostic(new TextSpan(19, 1), DiagnosticSeverity.Error, "saved, other line", "CS0103", "compiler"),
                new CodeDiagnostic(new TextSpan(0, 3), DiagnosticSeverity.Error, "no code")
            });

            CollectionAssert.AreEquivalent(new[] { "live", "no code", "saved, other line", "no code" }, Messages());
        }

        [Test]
        public void Invalidate_AsksEveryProviderAgain()
        {
            var document = new CodeDocument("abc");
            var provider = new FakeProvider { DebounceMs = 500 };

            Create(document, provider);
            _scheduler.Update();
            _scheduler.Invalidate();
            _scheduler.Update();

            Assert.AreEqual(2, provider.Runs);
        }

        [Test]
        public void Disposed_ItLetsGoOfTheDocumentAndThePublishers()
        {
            var document = new CodeDocument("abc");
            var provider = new FakeProvider { DebounceMs = 0 };
            var publisher = new FakePublisher();

            _scheduler = new AnalysisScheduler(document, new IDiagnosticProvider[] { provider }, new IDiagnosticPublisher[] { publisher }, "key", () => _now);
            _scheduler.Update();
            _scheduler.Dispose();

            document.Apply(new TextChange(0, 0, "x"));
            _scheduler.Update();

            Assert.AreEqual(1, provider.Runs);
            Assert.AreEqual(0, publisher.Subscribers);
            Assert.AreEqual(0, _scheduler.Diagnostics.Count);
        }

        private void Create(CodeDocument document, params IDiagnosticProvider[] providers)
        {
            _scheduler = new AnalysisScheduler(document, providers, null, null, () => _now);
        }

        private List<string> Messages()
        {
            var messages = new List<string>();

            foreach (CodeDiagnostic diagnostic in _scheduler.Diagnostics) messages.Add(diagnostic.Message);

            return messages;
        }

        private static CodeDiagnostic Error(int start, int length, string message)
        {
            return new CodeDiagnostic(new TextSpan(start, length), DiagnosticSeverity.Error, message);
        }

        #endregion

        #region Types

        private sealed class FakeProvider : IDiagnosticProvider
        {
            private int _runs;

            public Func<DocumentSnapshot, IReadOnlyList<CodeDiagnostic>> Report;

            public AnalysisThread Thread { get; set; } = AnalysisThread.Main;

            public int DebounceMs { get; set; }

            public int Runs => Volatile.Read(ref _runs);

            public volatile int LastThreadId;

            public volatile bool SawCancellation;

            public void Analyze(DocumentSnapshot snapshot, List<CodeDiagnostic> output, CancellationToken cancellation)
            {
                Interlocked.Increment(ref _runs);
                LastThreadId = System.Threading.Thread.CurrentThread.ManagedThreadId;

                IReadOnlyList<CodeDiagnostic> found = Report?.Invoke(snapshot);

                if (cancellation.IsCancellationRequested) SawCancellation = true;
                if (found != null) output.AddRange(found);
            }
        }

        private sealed class FakePublisher : IDiagnosticPublisher
        {
            public event Action<string, IReadOnlyList<CodeDiagnostic>> Published;

            public int Subscribers => Published?.GetInvocationList().Length ?? 0;

            public void Publish(string key, IReadOnlyList<CodeDiagnostic> diagnostics)
            {
                Published?.Invoke(key, diagnostics);
            }
        }

        #endregion
    }
}
