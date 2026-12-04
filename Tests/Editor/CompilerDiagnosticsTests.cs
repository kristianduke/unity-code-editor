using System.Collections.Generic;
using Hitbox.Code.CSharp.Editor;
using NUnit.Framework;

namespace Hitbox.Code.Tests
{
    /// <summary>
    /// Unity's compiler messages finding their way into a script's text: taking a message
    /// apart, placing it on a word, and reaching an editor that opens after the compile.
    /// </summary>
    public sealed class CompilerDiagnosticsTests
    {
        #region Fields

        private const string Assembly = "Hitbox.Code.Tests.Imaginary.dll";
        private const string Guid = "00000000000000000000000000c0de01";
        private const string OtherGuid = "00000000000000000000000000c0de02";

        #endregion

        #region Methods

        [TearDown]
        public void TearDown()
        {
            CompilerMessageStore.instance.Replace(Assembly, new List<CompilerMessageRecord>());
        }

        [TestCase("Assets\\A.cs(8,20): error CS1002: ; expected", "CS1002", "; expected")]
        [TestCase("Assets/A.cs(3,9): warning CS0219: The variable 'x' is assigned but its value is never used", "CS0219", "The variable 'x' is assigned but its value is never used")]
        [TestCase("Assets/A.cs(1,1): error CS0116: A namespace cannot directly contain members: fields", "CS0116", "A namespace cannot directly contain members: fields")]
        [TestCase("something with no position", "", "something with no position")]
        [TestCase("Assets/A.cs(1,1): unusual", "", "Assets/A.cs(1,1): unusual")]
        public void SplitMessage_SeparatesTheCodeFromTheSentence(string message, string code, string text)
        {
            CompilerMessageStore.SplitMessage(message, out string actualCode, out string actualText);

            Assert.AreEqual(code, actualCode);
            Assert.AreEqual(text, actualText);
        }

        [Test]
        public void SplitMessage_ToleratesNothing()
        {
            CompilerMessageStore.SplitMessage(null, out string code, out string text);

            Assert.AreEqual(string.Empty, code);
            Assert.AreEqual(string.Empty, text);
        }

        [TestCase("Assets\\Scripts\\A.cs", "Assets/Scripts/A.cs")]
        [TestCase("./Packages/com.x/Runtime/B.cs", "Packages/com.x/Runtime/B.cs")]
        [TestCase("Assets/A.cs", "Assets/A.cs")]
        public void NormalizePath_GivesAProjectPath(string path, string expected)
        {
            Assert.AreEqual(expected, CompilerMessageStore.NormalizePath(path));
        }

        [TestCase(2, 16, "missing")]
        [TestCase(2, 19, "missing")]
        [TestCase(2, 9, "return")]
        [TestCase(1, 5, "{")]
        [TestCase(2, 23, ";")]
        [TestCase(2, 400, ";")]
        [TestCase(3, 1, "}")]
        [TestCase(0, 0, "{")]
        [TestCase(99, 1, "}")]
        public void Locate_MarksTheWordAtThePosition(int line, int column, string expected)
        {
            var document = new CodeDocument("    {\n        return missing;\n}");

            Assert.AreEqual(expected, document.GetText(UnityCompilerDiagnostics.Locate(document, line, column)));
        }

        [Test]
        public void Locate_OnAnEmptyLine_IsEmptyButInsideTheDocument()
        {
            var document = new CodeDocument("a\n\nb");
            TextSpan span = UnityCompilerDiagnostics.Locate(document, 2, 1);

            Assert.AreEqual(2, span.Start);
            Assert.AreEqual(0, span.Length);
        }

        [Test]
        public void APublisher_TellsANewSubscriberWhatIsAlreadyKnown()
        {
            CompilerMessageStore.instance.Replace(Assembly, new List<CompilerMessageRecord> { Record(Guid, 1, 5, "CS0103", "no such name") });

            var document = new CodeDocument("int nope;");
            var received = new List<IReadOnlyList<CodeDiagnostic>>();

            using (var publisher = new UnityCompilerDiagnostics(document, Guid))
            {
                publisher.Published += (key, diagnostics) =>
                {
                    Assert.AreEqual(Guid, key);
                    received.Add(diagnostics);
                };

                Assert.AreEqual(1, received.Count);
                Assert.AreEqual(1, received[0].Count);

                CodeDiagnostic diagnostic = received[0][0];

                Assert.AreEqual("nope", document.GetText(diagnostic.Span));
                Assert.AreEqual(DiagnosticSeverity.Error, diagnostic.Severity);
                Assert.AreEqual("CS0103", diagnostic.Code);
                Assert.AreEqual("no such name", diagnostic.Message);
                Assert.AreEqual(UnityCompilerDiagnostics.SourceName, diagnostic.Source);
            }
        }

        [Test]
        public void APublisher_FollowsEachCompile_AndOnlyItsOwnScript()
        {
            var document = new CodeDocument("int nope;");
            var received = new List<int>();

            using (var publisher = new UnityCompilerDiagnostics(document, Guid))
            {
                publisher.Published += (key, diagnostics) => received.Add(diagnostics.Count);

                // Nothing is known yet, so there was nothing to say on subscribing.
                Assert.AreEqual(0, received.Count);

                CompilerMessageStore.instance.Replace(Assembly, new List<CompilerMessageRecord>
                {
                    Record(Guid, 1, 1, "CS1", "one"),
                    Record(Guid, 1, 5, "CS2", "two"),
                    Record(OtherGuid, 1, 1, "CS3", "elsewhere")
                });

                CollectionAssert.AreEqual(new[] { 2 }, received);

                // The next compile is clean: the script is told it has no messages left.
                CompilerMessageStore.instance.Replace(Assembly, new List<CompilerMessageRecord>());

                CollectionAssert.AreEqual(new[] { 2, 0 }, received);

                // A compile that only concerns another script says nothing here.
                CompilerMessageStore.instance.Replace(Assembly, new List<CompilerMessageRecord> { Record(OtherGuid, 1, 1, "CS3", "elsewhere") });

                CollectionAssert.AreEqual(new[] { 2, 0 }, received);
            }
        }

        [Test]
        public void APublisher_OnceDisposed_SaysNothingMore()
        {
            var received = 0;
            var publisher = new UnityCompilerDiagnostics(new CodeDocument("x"), Guid);

            publisher.Published += (key, diagnostics) => received++;
            publisher.Dispose();

            CompilerMessageStore.instance.Replace(Assembly, new List<CompilerMessageRecord> { Record(Guid, 1, 1, "CS1", "one") });

            Assert.AreEqual(0, received);
        }

        [Test]
        public void TheScheduler_ShowsCompilerMessagesForItsDocument()
        {
            CompilerMessageStore.instance.Replace(Assembly, new List<CompilerMessageRecord> { Record(Guid, 2, 1, "CS0103", "no such name") });

            var document = new CodeDocument("int a;\nnope;");

            using (var publisher = new UnityCompilerDiagnostics(document, Guid))
            using (var scheduler = new AnalysisScheduler(document, null, new IDiagnosticPublisher[] { publisher }, Guid, null))
            {
                scheduler.Update();

                Assert.AreEqual(1, scheduler.Diagnostics.Count);
                Assert.AreEqual("nope", document.GetText(scheduler.Diagnostics[0].Span));

                // Typing above the mark moves it along with the text it is under.
                document.Apply(new TextChange(0, 0, "// note\n"));
                scheduler.Update();

                Assert.AreEqual("nope", document.GetText(scheduler.Diagnostics[0].Span));
            }
        }

        private static CompilerMessageRecord Record(string guid, int line, int column, string code, string message)
        {
            return new CompilerMessageRecord
            {
                Guid = guid,
                Line = line,
                Column = column,
                Severity = DiagnosticSeverity.Error,
                Code = code,
                Message = message
            };
        }

        #endregion
    }
}
