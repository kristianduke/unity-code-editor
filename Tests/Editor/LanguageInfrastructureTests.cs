using System;
using System.Collections.Generic;
using Hitbox.Code.CSharp;
using Hitbox.Code.Python;
using NUnit.Framework;

namespace Hitbox.Code.Tests
{
    public sealed class LanguageInfrastructureTests
    {
        #region Fields

        private const string TestLanguageId = "hitbox-test-language";

        #endregion

        #region Methods

        [TearDown]
        public void RemoveTestLanguage()
        {
            CodeLanguageRegistry.Unregister(TestLanguageId);
        }

        [Test]
        public void BuiltInLanguages_AreRegistered()
        {
            Assert.AreSame(PythonLanguage.Instance, CodeLanguageRegistry.Find("python"));
            Assert.AreSame(PythonLanguage.Instance, CodeLanguageRegistry.Find("PYTHON"));
            Assert.AreSame(CSharpLanguage.Instance, CodeLanguageRegistry.FromExtension(".cs"));
            Assert.AreSame(PythonLanguage.Instance, CodeLanguageRegistry.FromExtension("py"));
            Assert.AreSame(CSharpLanguage.Instance, CodeLanguageRegistry.FromPath("Assets/Scripts.v2/Player.CS"));
        }

        [Test]
        public void UnknownLookups_ReturnNull()
        {
            Assert.IsNull(CodeLanguageRegistry.Find("no-such-language"));
            Assert.IsNull(CodeLanguageRegistry.Find(null));
            Assert.IsNull(CodeLanguageRegistry.FromExtension(".nope"));
            Assert.IsNull(CodeLanguageRegistry.FromExtension(null));
            Assert.IsNull(CodeLanguageRegistry.FromPath("Assets/folder.cs/README"));
            Assert.IsNull(CodeLanguageRegistry.FromPath(string.Empty));
        }

        [Test]
        public void Register_Twice_IsHarmless()
        {
            var language = new TestLanguage(".tlx");
            var raised = 0;

            Action onChanged = () => raised++;
            CodeLanguageRegistry.Changed += onChanged;

            try
            {
                CodeLanguageRegistry.Register(language);
                CodeLanguageRegistry.Register(language);
            }
            finally
            {
                CodeLanguageRegistry.Changed -= onChanged;
            }

            Assert.AreEqual(1, raised);
            Assert.AreSame(language, CodeLanguageRegistry.FromExtension(".tlx"));
        }

        [Test]
        public void Register_Replacement_TakesOverTheExtensions()
        {
            var first = new TestLanguage(".tlx", ".tly");
            var second = new TestLanguage(".tlx");

            CodeLanguageRegistry.Register(first);
            CodeLanguageRegistry.Register(second);

            Assert.AreSame(second, CodeLanguageRegistry.Find(TestLanguageId));
            Assert.AreSame(second, CodeLanguageRegistry.FromExtension(".tlx"));
            Assert.IsNull(CodeLanguageRegistry.FromExtension(".tly"));
        }

        [Test]
        public void Unregister_RemovesExtensionsAndProviders()
        {
            CodeLanguageRegistry.Register(new TestLanguage(".tlx"));
            CodeLanguageRegistry.AddServiceProvider(TestLanguageId, new MarkerProvider("extra", 0));

            Assert.IsTrue(CodeLanguageRegistry.Unregister(TestLanguageId));
            Assert.IsFalse(CodeLanguageRegistry.Unregister(TestLanguageId));
            Assert.IsNull(CodeLanguageRegistry.FromExtension(".tlx"));

            CodeLanguageRegistry.Register(new TestLanguage(".tlx"));

            using ICodeLanguageSession session = CreateSession(TestLanguageId);

            Assert.AreEqual(1, session.GetServices<Marker>().Count);
        }

        [Test]
        public void Session_ForAnUnknownLanguage_HasNoServices()
        {
            using ICodeLanguageSession session = CreateSession("no-such-language");

            Assert.IsNull(session.Language);
            Assert.IsNull(session.GetService<ILineTokenizer>());
            Assert.AreEqual(0, session.GetServices<IDiagnosticProvider>().Count);
        }

        [Test]
        public void Session_ForPython_HasATokenizerAndAnIndenter()
        {
            using ICodeLanguageSession session = CreateSession("python");

            Assert.AreSame(PythonLanguage.Instance, session.Language);
            Assert.IsInstanceOf<PythonTokenizer>(session.GetService<ILineTokenizer>());
            Assert.IsInstanceOf<PythonIndentation>(session.GetService<IIndentationService>());
        }

        [Test]
        public void ServiceProviders_AddToALanguage_InPriorityOrder()
        {
            CodeLanguageRegistry.Register(new TestLanguage(".tlx"));
            CodeLanguageRegistry.AddServiceProvider(TestLanguageId, new MarkerProvider("high", 10));

            using ICodeLanguageSession session = CreateSession(TestLanguageId);

            IReadOnlyList<Marker> markers = session.GetServices<Marker>();

            Assert.AreEqual(2, markers.Count);
            Assert.AreEqual("high", markers[0].Name);
            Assert.AreEqual("language", markers[1].Name);
            Assert.AreEqual("high", session.GetService<Marker>().Name);
        }

        [Test]
        public void ServiceProvider_OfTheSameType_ReplacesTheEarlierOne()
        {
            CodeLanguageRegistry.Register(new TestLanguage(".tlx"));
            CodeLanguageRegistry.AddServiceProvider(TestLanguageId, new MarkerProvider("old", 10));
            CodeLanguageRegistry.AddServiceProvider(TestLanguageId, new MarkerProvider("new", 10));

            using ICodeLanguageSession session = CreateSession(TestLanguageId);

            Assert.AreEqual(2, session.GetServices<Marker>().Count);
            Assert.AreEqual("new", session.GetService<Marker>().Name);
        }

        [Test]
        public void ServiceProvider_MayBeAddedBeforeItsLanguage()
        {
            CodeLanguageRegistry.AddServiceProvider(TestLanguageId, new MarkerProvider("early", 10));
            CodeLanguageRegistry.Register(new TestLanguage(".tlx"));

            using ICodeLanguageSession session = CreateSession(TestLanguageId);

            Assert.AreEqual("early", session.GetService<Marker>().Name);
        }

        [Test]
        public void DisposingASession_DisposesItsServices()
        {
            CodeLanguageRegistry.Register(new TestLanguage(".tlx"));

            ICodeLanguageSession session = CreateSession(TestLanguageId);
            Marker marker = session.GetService<Marker>();

            session.Dispose();
            session.Dispose();

            Assert.AreEqual(1, marker.DisposeCount);
        }

        [Test]
        public void ServiceProvider_MayRemoveWhatTheLanguageContributed_WhichIsDisposed()
        {
            CodeLanguageRegistry.Register(new TestLanguage(".tlx"));
            CodeLanguageRegistry.AddServiceProvider(TestLanguageId, new ReplacingProvider());

            using ICodeLanguageSession session = CreateSession(TestLanguageId);

            Assert.AreEqual(1, session.GetServices<Marker>().Count);
            Assert.AreEqual("replacement", session.GetService<Marker>().Name);
            Assert.AreEqual(1, ReplacingProvider.LastRemoved.DisposeCount);
            Assert.AreEqual("language", ReplacingProvider.LastRemoved.Name);
        }

        [Test]
        public void TokenKinds_BuiltIns_HaveNamesAndAreTheirOwnFallback()
        {
            Assert.AreEqual("Text", TokenKind.Text.Name);
            Assert.AreEqual("Keyword", TokenKind.Keyword.Name);
            Assert.AreEqual("Error", TokenKind.Error.Name);
            Assert.AreEqual(TokenKind.Comment, TokenKind.Comment.Fallback);
            Assert.IsTrue(TokenKind.TryFind("string", out TokenKind found));
            Assert.AreEqual(TokenKind.String, found);
            Assert.IsFalse(TokenKind.TryFind("no-such-kind", out _));
        }

        [Test]
        public void TokenKinds_Register_IsIdempotent_AndFallsBackToABuiltIn()
        {
            TokenKind regex = TokenKind.Register("HitboxTestRegex", TokenKind.String);
            TokenKind again = TokenKind.Register("hitboxtestregex", TokenKind.Comment);
            TokenKind nested = TokenKind.Register("HitboxTestRegexFlag", regex);

            Assert.AreEqual(regex, again);
            Assert.AreEqual("HitboxTestRegex", regex.Name);
            Assert.AreEqual(TokenKind.String, regex.Fallback);
            Assert.AreEqual(TokenKind.String, nested.Fallback);
            Assert.Greater(TokenKind.Count, regex.Id);
        }

        [Test]
        public void WordSet_MatchesSlicesWithoutCopying()
        {
            var words = new WordSet("def", "class", "return", "def", string.Empty, null);

            Assert.AreEqual(3, words.Count);
            Assert.IsTrue(words.Contains("  class ".AsSpan(2, 5)));
            Assert.IsTrue(words.Contains("def".AsSpan()));
            Assert.IsFalse(words.Contains("Def".AsSpan()));
            Assert.IsFalse(words.Contains("de".AsSpan()));
            Assert.IsFalse(words.Contains(ReadOnlySpan<char>.Empty));
        }

        [Test]
        public void TokenStore_ReportsOnlyTheLinesThatChanged()
        {
            var document = new CodeDocument("a = 1\nb = 2\nc = 3");
            var ranges = new List<(int first, int last)>();

            using var store = new LineTokenStore(document, PythonTokenizer.Instance);

            store.LinesChanged += (first, last) => ranges.Add((first, last));

            // Typing inside line 1 touches line 1 alone.
            document.Apply(new TextChange(document.GetLineSpan(1).Start, 0, "x"));
            Assert.AreEqual((1, 1), ranges[^1]);

            // Splitting line 0 touches the two halves and nothing below.
            document.Apply(new TextChange(document.GetLineSpan(0).End, 0, "\n"));
            Assert.AreEqual((0, 1), ranges[^1]);
            Assert.AreEqual(4, store.LineCount);

            // Opening a triple-quoted string recolours everything below it.
            document.Apply(new TextChange(0, 0, "'''"));
            Assert.AreEqual((0, 3), ranges[^1]);
            Assert.AreEqual(TokenKind.String, store.GetTokens(3)[0].Kind);

            // Closing it again on the same line brings the rest back.
            document.Apply(new TextChange(3, 0, "'''"));
            Assert.AreEqual((0, 3), ranges[^1]);
            Assert.AreEqual(TokenKind.Identifier, store.GetTokens(3)[0].Kind);
        }

        [Test]
        public void TokenStore_FollowsSetTextAndUndo()
        {
            var document = new CodeDocument("x = 1");

            using var store = new LineTokenStore(document, PythonTokenizer.Instance);

            document.SetText("def f():\n    pass\n");

            Assert.AreEqual(3, store.LineCount);
            Assert.AreEqual(TokenKind.Function, store.GetTokens(0)[1].Kind);
            Assert.AreEqual(0, store.GetTokens(2).Count);

            document.Apply(new TextChange(0, document.Length, "'''\n\n'''"), false);
            Assert.AreEqual(TokenKind.String, store.GetTokens(2)[0].Kind);

            document.Undo(out _);

            Assert.AreEqual(3, store.LineCount);
            Assert.AreEqual(TokenKind.Keyword, store.GetTokens(0)[0].Kind);
        }

        [Test]
        public void TokenStore_AfterDispose_StopsFollowing()
        {
            var document = new CodeDocument("x");
            var store = new LineTokenStore(document, PythonTokenizer.Instance);

            store.Dispose();
            document.Apply(new TextChange(0, 0, "\n\n"));

            Assert.AreEqual(1, store.LineCount);
        }

        private static ICodeLanguageSession CreateSession(string languageId)
        {
            return CodeLanguageRegistry.CreateSession(languageId, new CodeSessionContext(new CodeDocument()));
        }

        #endregion

        #region Types

        private sealed class Marker : IDisposable
        {
            public readonly string Name;
            public int DisposeCount;

            public Marker(string name)
            {
                Name = name;
            }

            public void Dispose()
            {
                DisposeCount++;
            }
        }

        private sealed class MarkerProvider : ICodeServiceProvider
        {
            private readonly string _name;
            private readonly int _priority;

            public MarkerProvider(string name, int priority)
            {
                _name = name;
                _priority = priority;
            }

            public void Contribute(CodeSessionContext context, ICodeServiceCollection services)
            {
                services.Add(new Marker(_name), _priority);
            }
        }

        private sealed class ReplacingProvider : ICodeServiceProvider
        {
            public static Marker LastRemoved;

            public void Contribute(CodeSessionContext context, ICodeServiceCollection services)
            {
                int removed = services.Remove<Marker>(marker =>
                {
                    if (marker.Name != "language") return false;

                    LastRemoved = marker;
                    return true;
                });

                Assert.AreEqual(1, removed);
                Assert.AreEqual(0, services.Remove<Marker>(marker => false));

                services.Add(new Marker("replacement"));
            }
        }

        private sealed class TestLanguage : ICodeLanguage
        {
            public string Id => TestLanguageId;

            public string DisplayName => "Test";

            public IReadOnlyList<string> FileExtensions { get; }

            public LanguageConfiguration Configuration { get; } = new LanguageConfiguration();

            public TestLanguage(params string[] extensions)
            {
                FileExtensions = extensions;
            }

            public void Contribute(CodeSessionContext context, ICodeServiceCollection services)
            {
                services.Add(new Marker("language"));
            }
        }

        #endregion
    }
}
