using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Hitbox.Code.CSharp;
using Hitbox.Code.CSharp.Roslyn.Editor;
using Hitbox.Code.Editor;
using Hitbox.Code.Roslyn;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine.TestTools;
using Assembly = System.Reflection.Assembly;

namespace Hitbox.Code.Tests
{
    /// <summary>
    /// The bundled compiler: that it is sealed off from everything else, that it works, and
    /// that it agrees with Unity's own compiler.
    /// </summary>
    public sealed class RoslynTests
    {
        #region Fields

        private const string PluginPath = "Packages/com.hitbox.code/Editor/CSharp.Roslyn/Plugins/Hitbox.Code.Roslyn.dll";

        // A script in a small assembly, so that building its project is quick.
        private const string ScriptPath = "Packages/com.hitbox.code/Runtime/CSharp/CSharpLanguage.cs";

        private static readonly Regex ErrorCode = new Regex(@"\berror (CS\d{4})\b");

        // Each case is its own file with its own class names, so they do not disturb one
        // another. Unity's compiler stops after parsing when anything fails to parse, so the
        // mistakes in syntax are compiled apart from the rest.
        private static readonly string[] SyntaxCorpus =
        {
            "class MissingSemicolon\n{\n    void M()\n    {\n        int a = 1\n    }\n}\n",
            "class Unclosed\n{\n    void M()\n    {\n    }\n",
            "class BadToken\n{\n    void M()\n    {\n        int a = 1 # 2;\n    }\n}\n"
        };

        private static readonly string[] SemanticCorpus =
        {
            "class UnknownName\n{\n    int M()\n    {\n        return missing;\n    }\n}\n",
            "class WrongType\n{\n    void M()\n    {\n        int a = \"text\";\n    }\n}\n",
            "class NotAllPaths\n{\n    int M(bool b)\n    {\n        if (b) return 1;\n    }\n}\n",
            "class UnknownMember\n{\n    void M()\n    {\n        \"x\".Nope();\n    }\n}\n",
            "class MissingArgument\n{\n    void M(int a) { }\n\n    void N()\n    {\n        M();\n    }\n}\n",
            "using UnityEngine;\n\npublic sealed class Valid : MonoBehaviour\n{\n    [SerializeField] private float _speed = 90f;\n\n    private void Update()\n    {\n        transform.Rotate(0f, _speed * Time.deltaTime, 0f);\n    }\n}\n",
            "using UnityEngine;\n\npublic sealed class WrongUnityMember : MonoBehaviour\n{\n    private void Update()\n    {\n        transform.Spin(1f);\n        Debug.Log(Time.deltaTimeX);\n    }\n}\n"
        };

        private bool _savedEnabled;
        private bool _savedWholeProject;

        #endregion

        #region Methods

        [SetUp]
        public void SetUp()
        {
            _savedEnabled = RoslynSettings.instance.Enabled;
            _savedWholeProject = RoslynSettings.instance.WholeProject;
        }

        [TearDown]
        public void TearDown()
        {
            RoslynSettings.instance.Enabled = _savedEnabled;
            RoslynSettings.instance.WholeProject = _savedWholeProject;
        }

        [Test]
        public void Bundle_ExportsOnlyTheFacade()
        {
            Assembly bundle = typeof(CSharpAnalysisSession).Assembly;

            Assert.AreEqual("Hitbox.Code.Roslyn", bundle.GetName().Name);

            foreach (Type type in bundle.GetExportedTypes())
            {
                StringAssert.StartsWith("Hitbox.Code.Roslyn.", type.FullName);
            }
        }

        [Test]
        public void Bundle_ReferencesOnlyNetStandard()
        {
            var names = new List<string>();

            foreach (AssemblyName reference in typeof(CSharpAnalysisSession).Assembly.GetReferencedAssemblies()) names.Add(reference.Name);

            CollectionAssert.AreEqual(new[] { "netstandard" }, names);
        }

        [Test]
        public void Bundle_KeepsItsOwnCopiesOfTheLibrariesItNeeds()
        {
            Type ours = typeof(CSharpAnalysisSession).Assembly.GetType("System.Collections.Immutable.ImmutableArray`1");

            Assert.IsNotNull(ours);
            Assert.IsFalse(ours.IsPublic);

            // The Editor may load its own copy; the two are different types and never meet.
            Type theirs = Type.GetType("System.Collections.Immutable.ImmutableArray`1, System.Collections.Immutable");

            Assert.AreNotSame(ours, theirs);
        }

        [Test]
        public void Bundle_IsForTheEditorOnly()
        {
            var importer = (PluginImporter)AssetImporter.GetAtPath(PluginPath);

            Assert.IsNotNull(importer, "The plugin is not at " + PluginPath);
            Assert.IsTrue(importer.GetCompatibleWithEditor());
            Assert.IsFalse(importer.GetCompatibleWithAnyPlatform());
            Assert.IsFalse(importer.GetCompatibleWithPlatform(BuildTarget.StandaloneWindows64));
            Assert.IsFalse(importer.GetCompatibleWithPlatform(BuildTarget.StandaloneOSX));
            Assert.IsFalse(importer.GetCompatibleWithPlatform(BuildTarget.WebGL));
            Assert.IsFalse(importer.GetCompatibleWithPlatform(BuildTarget.Android));
            Assert.IsFalse(importer.GetCompatibleWithPlatform(BuildTarget.iOS));
        }

        [Test]
        public void Syntax_AMissingSemicolon_IsFound_AndAnEditFixesIt()
        {
            using var session = new CSharpAnalysisSession("9.0", null);
            string text = "class A\n{\n    int x = 1\n}\n";

            session.SetText(text);

            List<RoslynDiagnostic> found = SyntaxDiagnostics(session);

            Assert.AreEqual(1, found.Count);
            Assert.AreEqual("CS1002", found[0].Id);

            session.ApplyChange(text.IndexOf("1\n", StringComparison.Ordinal) + 1, 0, ";");

            Assert.AreEqual(0, SyntaxDiagnostics(session).Count);
            Assert.AreEqual("class A\n{\n    int x = 1;\n}\n", session.GetText());
        }

        [Test]
        public void Syntax_FollowsTheDefinedSymbols()
        {
            using var session = new CSharpAnalysisSession("9.0", new[] { "LATER" });

            session.SetText("class A\n{\n#if LATER\n    int x = \n#endif\n}\n");

            Assert.Greater(SyntaxDiagnostics(session).Count, 0);

            session.SetOptions("9.0", null);

            Assert.AreEqual(0, SyntaxDiagnostics(session).Count);
        }

        /// <remarks>
        /// The compiler parses every version's syntax and reports a feature that is too new
        /// when it binds, so the language version shows only once there is a compilation.
        /// </remarks>
        [Test]
        public void Compilation_FollowsTheLanguageVersion()
        {
            string[] references = RoslynProject.Find(ScriptPath).References;

            using var older = new CSharpAnalysisSession("9.0", null);
            using var newer = new CSharpAnalysisSession("10.0", null);

            older.SetText("namespace N;\nclass A { }\n");
            newer.SetText("namespace N;\nclass A { }\n");

            Assert.AreEqual("9.0", older.LanguageVersion);
            Assert.AreEqual("10.0", newer.LanguageVersion);
            Assert.IsTrue(older.SetCompilation("T", references, null, false, CancellationToken.None));
            Assert.IsTrue(newer.SetCompilation("T", references, null, false, CancellationToken.None));

            List<RoslynDiagnostic> found = SemanticErrors(older);

            Assert.AreEqual(1, found.Count);
            Assert.AreEqual("CS8773", found[0].Id);
            Assert.AreEqual(0, SemanticErrors(newer).Count);
        }

        [Test]
        public void Syntax_ChecksRunOnAWorkerThread()
        {
            using var session = new CSharpAnalysisSession("9.0", null);

            session.SetText("class A { void M() { int x = } }");

            int count = Task.Run(() => SyntaxDiagnostics(session).Count).Result;

            Assert.Greater(count, 0);
        }

        [Test]
        public void Classify_ColoursNamesByWhatTheyAre()
        {
            using var session = new CSharpAnalysisSession("9.0", null);
            string text = "class Box\n{\n    // note\n    int Size() { return 42; }\n}\n";

            session.SetText(text);

            var spans = new List<RoslynSpan>();

            session.Classify(0, text.Length, spans, CancellationToken.None);

            Assert.AreEqual(RoslynSpanKind.Keyword, KindAt(spans, text.IndexOf("class", StringComparison.Ordinal)));
            Assert.AreEqual(RoslynSpanKind.Type, KindAt(spans, text.IndexOf("Box", StringComparison.Ordinal)));
            Assert.AreEqual(RoslynSpanKind.Comment, KindAt(spans, text.IndexOf("// note", StringComparison.Ordinal)));
            Assert.AreEqual(RoslynSpanKind.Method, KindAt(spans, text.IndexOf("Size", StringComparison.Ordinal)));
            Assert.AreEqual(RoslynSpanKind.Number, KindAt(spans, text.IndexOf("42", StringComparison.Ordinal)));
        }

        [Test]
        public void Mark_AZeroWidthSpan_IsOnTheCharacterBeforeIt()
        {
            string text = "int a = 1   \nint b;";

            Assert.AreEqual(new TextSpan(8, 1), RoslynDocument.Mark(text, 12, 0));
            Assert.AreEqual(new TextSpan(4, 1), RoslynDocument.Mark(text, 4, 1));
            Assert.AreEqual(new TextSpan(13, 1), RoslynDocument.Mark(text, 13, 0));
            Assert.AreEqual(new TextSpan(text.Length - 1, 1), RoslynDocument.Mark(text, text.Length, 0));
        }

        [Test]
        public void Document_WithSyntaxOnly_ReportsTheCompilersMessage()
        {
            using var document = new RoslynDocument(RoslynProject.Find(ScriptPath), false);
            string text = "class A\n{\n    int x = 1\n}\n";

            List<CodeDiagnostic> found = Analyze(document, text);

            Assert.IsFalse(document.WholeProject);
            Assert.AreEqual(1, found.Count);
            Assert.AreEqual("CS1002", found[0].Code);
            Assert.AreEqual(new TextSpan(text.IndexOf('1'), 1), found[0].Span);
        }

        [Test]
        public void Document_WithTheWholeProject_FindsWhatOnlyTheProjectKnows()
        {
            string text = File.ReadAllText(ScriptPath);

            using var document = new RoslynDocument(RoslynProject.Find(ScriptPath), true);

            Assert.IsTrue(document.WholeProject);
            Assert.AreEqual(0, Analyze(document, text).Count, "The script as it is compiles.");

            string broken = text.Replace("services.Add<ILineTokenizer>(CSharpTokenizer.Instance);", "services.Add<ILineTokenizer>(CSharpTokenizer.Missing);");

            Assert.AreNotEqual(text, broken);

            List<CodeDiagnostic> found = Analyze(document, broken);

            Assert.AreEqual(1, found.Count);
            Assert.AreEqual("CS0117", found[0].Code);
            Assert.IsTrue(document.IsProjectReady);
        }

        [Test]
        public void Document_WithTheWholeProject_CompletesMembersAfterADot()
        {
            string text = File.ReadAllText(ScriptPath);
            int at = text.IndexOf("services.Add<ILineTokenizer>", StringComparison.Ordinal);
            string probe = text.Insert(at, "UnityEngine.Debug.\n            ");

            using var document = new RoslynDocument(RoslynProject.Find(ScriptPath), true);

            List<string> members = Complete(document, probe, at + "UnityEngine.Debug.".Length);

            CollectionAssert.Contains(members, "Log");
            CollectionAssert.Contains(members, "LogWarning");
            CollectionAssert.DoesNotContain(members, "ToString");

            string instance = text.Insert(at, "LanguageId.\n            ");

            members = Complete(document, instance, at + "LanguageId.".Length);

            CollectionAssert.Contains(members, "Length");
            CollectionAssert.Contains(members, "Substring");
            CollectionAssert.DoesNotContain(members, "Empty");

            // Everything in scope, private members of the class included.
            members = Complete(document, text, at);

            CollectionAssert.Contains(members, "services");
            CollectionAssert.Contains(members, "KeywordCompletions");
            CollectionAssert.Contains(members, "CSharpTokenizer");
        }

        [Test]
        public void Session_ForAScript_UsesTheCompilerInsteadOfTheTokenChecks()
        {
            RoslynSettings.instance.Enabled = true;
            RoslynSettings.instance.WholeProject = false;

            var document = new CodeDocument("class A { }", CSharpLanguage.LanguageId);

            using (ICodeLanguageSession session = CodeLanguageRegistry.CreateSession(CSharpLanguage.LanguageId, new CodeSessionContext(document, AssetFileSource.FromPath(ScriptPath), true)))
            {
                Assert.IsTrue(Has<IDiagnosticProvider, RoslynDiagnosticProvider>(session));
                Assert.IsFalse(Has<IDiagnosticProvider, LexicalDiagnosticProvider>(session));
                Assert.IsFalse(Has<ICompletionProvider, RoslynCompletionProvider>(session));
                Assert.IsTrue(Has<ICompletionProvider, DocumentWordCompletionProvider>(session));
            }

            RoslynSettings.instance.WholeProject = true;

            using (ICodeLanguageSession session = CodeLanguageRegistry.CreateSession(CSharpLanguage.LanguageId, new CodeSessionContext(document, AssetFileSource.FromPath(ScriptPath), true)))
            {
                Assert.IsTrue(Has<ICompletionProvider, RoslynCompletionProvider>(session));
                Assert.IsFalse(Has<ICompletionProvider, DocumentWordCompletionProvider>(session));
            }

            RoslynSettings.instance.Enabled = false;

            using (ICodeLanguageSession session = CodeLanguageRegistry.CreateSession(CSharpLanguage.LanguageId, new CodeSessionContext(document, AssetFileSource.FromPath(ScriptPath), true)))
            {
                Assert.IsFalse(Has<IDiagnosticProvider, RoslynDiagnosticProvider>(session));
                Assert.IsTrue(Has<IDiagnosticProvider, LexicalDiagnosticProvider>(session));
            }
        }

        [Test]
        public void Session_ForASnippet_KeepsTheTokenChecks()
        {
            RoslynSettings.instance.Enabled = true;

            var document = new CodeDocument("x > 3", CSharpLanguage.LanguageId);

            using ICodeLanguageSession session = CodeLanguageRegistry.CreateSession(CSharpLanguage.LanguageId, new CodeSessionContext(document, null, true));

            Assert.IsFalse(Has<IDiagnosticProvider, RoslynDiagnosticProvider>(session));
            Assert.IsTrue(Has<IDiagnosticProvider, LexicalDiagnosticProvider>(session));
        }

        /// <summary>
        /// Compiles the corpus with Unity's compiler and with the bundled one, with the same
        /// references and symbols, and expects the same errors on the same lines.
        /// </summary>
        [UnityTest]
        public IEnumerator Corpus_ErrorsMatchUnitysCompiler()
        {
            yield return CompareWithUnity("Syntax", SyntaxCorpus, 3);
            yield return CompareWithUnity("Semantic", SemanticCorpus, 6);
        }

        private static IEnumerator CompareWithUnity(string name, string[] corpus, int least)
        {
            string folder = Path.Combine("Temp", "HitboxCodeRoslynCorpus", name);

            if (Directory.Exists(folder)) Directory.Delete(folder, true);

            Directory.CreateDirectory(folder);

            var files = new string[corpus.Length];

            for (var i = 0; i < corpus.Length; i++)
            {
                files[i] = Path.Combine(folder, name + i + ".cs").Replace('\\', '/');
                File.WriteAllText(files[i], corpus[i]);
            }

            // AssemblyBuilder is marked obsolete, but it is still the only public way to have
            // Unity's own compiler build a set of files, which is the point of this test.
#pragma warning disable CS0618
            var builder = new AssemblyBuilder(Path.Combine(folder, "Corpus.dll").Replace('\\', '/'), files)
            {
                referencesOptions = ReferencesOptions.UseEngineModules
            };
#pragma warning restore CS0618

            CompilerMessage[] messages = null;

            builder.buildFinished += (_, result) => messages = result;

            while (!builder.Build()) yield return null;

            DateTime deadline = DateTime.UtcNow.AddMinutes(2);

            while (messages == null && DateTime.UtcNow < deadline) yield return null;

            Assert.IsNotNull(messages, "Unity's compiler did not finish.");

            var expected = new SortedSet<string>();

            foreach (CompilerMessage message in messages)
            {
                if (message.type != CompilerMessageType.Error) continue;

                Match code = ErrorCode.Match(message.message);

                Assert.IsTrue(code.Success, "No error code in: " + message.message);

                expected.Add(Path.GetFileName(message.file) + ":" + message.line + ":" + code.Groups[1].Value);
            }

            Assert.GreaterOrEqual(expected.Count, least, "Unity's compiler found less than the corpus holds.");

            var actual = new SortedSet<string>();
            var references = new List<string>();

            foreach (string reference in builder.defaultReferences) references.Add(Path.GetFullPath(reference));

            for (var i = 0; i < files.Length; i++)
            {
                using var session = new CSharpAnalysisSession(builder.compilerOptions.LanguageVersion, builder.defaultDefines);

                session.SetText(corpus[i]);

                Assert.IsTrue(session.SetCompilation("Corpus", references.ToArray(), null, false, CancellationToken.None));

                var found = new List<RoslynDiagnostic>();

                session.GetSemanticDiagnostics(found, RoslynSeverity.Error, CancellationToken.None);

                var snapshot = new DocumentSnapshot(corpus[i]);

                foreach (RoslynDiagnostic diagnostic in found)
                {
                    actual.Add(Path.GetFileName(files[i]) + ":" + (snapshot.GetPosition(diagnostic.Start).Line + 1) + ":" + diagnostic.Id);
                }
            }

            // Left in place when this fails, so that the cases can be looked at.
            CollectionAssert.AreEqual(expected, actual, name + " corpus. Unity: " + string.Join(", ", expected) + ". Bundled: " + string.Join(", ", actual) + ".");

            Directory.Delete(folder, true);
        }

        private static List<RoslynDiagnostic> SyntaxDiagnostics(CSharpAnalysisSession session)
        {
            var found = new List<RoslynDiagnostic>();

            session.GetSyntaxDiagnostics(found, CancellationToken.None);

            return found;
        }

        private static List<RoslynDiagnostic> SemanticErrors(CSharpAnalysisSession session)
        {
            var found = new List<RoslynDiagnostic>();

            session.GetSemanticDiagnostics(found, RoslynSeverity.Error, CancellationToken.None);

            return found;
        }

        private static List<CodeDiagnostic> Analyze(RoslynDocument document, string text)
        {
            var found = new List<CodeDiagnostic>();

            document.Analyze(new DocumentSnapshot(text, CSharpLanguage.LanguageId), found, CancellationToken.None);

            return found;
        }

        private static List<string> Complete(RoslynDocument document, string text, int offset)
        {
            var items = new List<CompletionItem>();

            document.Complete(new DocumentSnapshot(text, CSharpLanguage.LanguageId), offset, items, CancellationToken.None);

            var labels = new List<string>();

            foreach (CompletionItem item in items) labels.Add(item.Label);

            return labels;
        }

        private static int KindAt(List<RoslynSpan> spans, int offset)
        {
            foreach (RoslynSpan span in spans)
            {
                if (span.Start <= offset && offset < span.Start + span.Length) return span.Kind;
            }

            return 0;
        }

        private static bool Has<TService, TImplementation>(ICodeLanguageSession session) where TService : class
        {
            foreach (TService service in session.GetServices<TService>())
            {
                if (service is TImplementation) return true;
            }

            return false;
        }

        #endregion
    }
}
