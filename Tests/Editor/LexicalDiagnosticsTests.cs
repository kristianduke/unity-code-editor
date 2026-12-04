using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Hitbox.Code.CSharp;
using Hitbox.Code.Python;
using NUnit.Framework;

namespace Hitbox.Code.Tests
{
    /// <summary>
    /// The checks that need only the tokens. Expected values are written as the underlined text
    /// followed by the message, which reads better than offsets.
    /// </summary>
    public sealed class LexicalDiagnosticsTests
    {
        #region Methods

        [Test]
        public void BalancedBrackets_ReportNothing()
        {
            Assert.AreEqual(string.Empty, CSharp("void F(int[] a) { a[0] = (1 + 2); }"));
        }

        [Test]
        public void ABracketLeftOpen_IsReportedWhereItOpened()
        {
            Assert.AreEqual("[(] '(' is never closed.", CSharp("x = (1 + 2;\ny = 3;"));
        }

        [Test]
        public void AClosingBracketWithNothingToClose_IsReported()
        {
            Assert.AreEqual("[)] ')' has no opening bracket to match.", CSharp("x = 1 + 2);"));
        }

        [Test]
        public void ABracketSkippedOverByAnOuterClose_IsTheOneReported()
        {
            Assert.AreEqual("[[] '[' is never closed.", CSharp("f(a[1);"));
        }

        [Test]
        public void BracketsInStringsAndComments_DoNotCount()
        {
            Assert.AreEqual(string.Empty, CSharp("var s = \"(\"; // )]\n/* { */ var c = '[';"));
        }

        [Test]
        public void ACharacterTheTokenizerRejects_IsReported()
        {
            Assert.AreEqual("[`] Unexpected character '`'.", CSharp("int a = `1;"));
        }

        [Test]
        public void TheNumberOfDiagnostics_IsCapped()
        {
            var provider = new LexicalDiagnosticProvider(CSharpTokenizer.Instance) { MaxDiagnostics = 5 };

            Assert.AreEqual(5, Run(provider, new string(')', 100)).Count);
        }

        [Test]
        public void ACancelledPass_StopsByThrowing()
        {
            using var source = new CancellationTokenSource();

            source.Cancel();

            var provider = new LexicalDiagnosticProvider(CSharpTokenizer.Instance);

            Assert.Throws<OperationCanceledException>(() => provider.Analyze(new DocumentSnapshot("x"), new List<CodeDiagnostic>(), source.Token));
        }

        [Test]
        public void TheSameProvider_GivesTheSameAnswerTwice()
        {
            var provider = Provider(PythonLanguage.Instance);
            const string source = "def f(:\n        x = 'a\n  y = 1\n";

            Assert.AreEqual(Describe(source, Run(provider, source)), Describe(source, Run(provider, source)));
        }

        [Test]
        public void CSharp_ValidCode_ReportsNothing()
        {
            const string source =
                "using System;\n" +
                "\n" +
                "namespace Sample\n" +
                "{\n" +
                "    /* block\n" +
                "       comment ( [ { */\n" +
                "    public sealed class Thing<T> where T : class\n" +
                "    {\n" +
                "        private readonly string _text = @\"line one \"\"quoted\"\"\n" +
                "line two (\";\n" +
                "        private char _open = '(', _quote = '\\'';\n" +
                "\n" +
                "        public string Describe(int[] values) => $\"{values[0]} of {values.Length} {{literal}}\";\n" +
                "\n" +
                "        public string Raw() => \"\"\"\n" +
                "            raw text with \" and ( inside\n" +
                "            \"\"\";\n" +
                "    }\n" +
                "}\n";

            Assert.AreEqual(string.Empty, CSharp(source));
        }

        [Test]
        public void CSharp_AStringLeftOpen_IsReported()
        {
            Assert.AreEqual("[\"abc;] This literal is missing its closing quote.", CSharp("var s = \"abc;\nvar t = 1;"));
        }

        [Test]
        public void CSharp_ACharacterLiteralLeftOpen_IsReported()
        {
            Assert.AreEqual("['] This literal is missing its closing quote.", CSharp("var c = ';"));
        }

        [Test]
        public void CSharp_ACommentLeftOpen_IsReportedWhereItOpened()
        {
            Assert.AreEqual("[/*] This comment is never closed.", CSharp("int a; /* never\nends\n"));
        }

        [Test]
        public void CSharp_AVerbatimStringLeftOpen_IsReportedWhereItOpened()
        {
            Assert.AreEqual("[@\"] This string is never closed.", CSharp("var s = @\"one\ntwo\n"));
        }

        [Test]
        public void CSharp_EachBranchOfAConditionalMayOpenTheSameBrace()
        {
            const string source =
                "void F()\n" +
                "{\n" +
                "#if UNITY_EDITOR\n" +
                "    if (a) {\n" +
                "#elif UNITY_STANDALONE\n" +
                "    if (b) {\n" +
                "#else\n" +
                "    if (c) {\n" +
                "#endif\n" +
                "        Run();\n" +
                "    }\n" +
                "}\n";

            Assert.AreEqual(string.Empty, CSharp(source));
        }

        [Test]
        public void CSharp_ConditionalsNest()
        {
            const string source =
                "#if A\n" +
                "void F() {\n" +
                "#if B\n" +
                "    G(\n" +
                "#else\n" +
                "    H(\n" +
                "#endif\n" +
                "    1);\n" +
                "}\n" +
                "#else\n" +
                "void F() { ( }\n" +
                "#endif\n" +
                "int x = (1;\n";

            Assert.AreEqual("[(] '(' is never closed.", CSharp(source));
        }

        [Test]
        public void Python_ValidCode_ReportsNothing()
        {
            const string source =
                "import math\n" +
                "\n" +
                "# a comment at the margin\n" +
                "class Shape(Base):\n" +
                "    \"\"\"Docstring with ( and :\n" +
                "  indented oddly inside the string.\"\"\"\n" +
                "\n" +
                "    def area(self, scale=1.5):\n" +
                "            # a comment indented too far\n" +
                "        values = [\n" +
                "    1, 2,\n" +
                "                3,\n" +
                "        ]\n" +
                "        table = {'a':\n" +
                "            1}\n" +
                "        total = 1 + \\\n" +
                "  2\n" +
                "        if (scale > 1 and\n" +
                "                total):\n" +
                "            return math.pi * scale\n" +
                "        elif total: return 0\n" +
                "        else:\n" +
                "            pass\n" +
                "\n" +
                "        return values[0:\n" +
                "            2]\n" +
                "\n" +
                "print(Shape().area())\n";

            Assert.AreEqual(string.Empty, Python(source));
        }

        [Test]
        public void Python_AStringLeftOpen_IsReported()
        {
            Assert.AreEqual("['abc] This literal is missing its closing quote.", Python("x = 'abc\ny = 1\n"));
        }

        [Test]
        public void Python_ATripleQuotedStringLeftOpen_IsReportedWhereItOpened()
        {
            Assert.AreEqual("[\"\"\"] This string is never closed.", Python("x = \"\"\"abc\nmore\n"));
        }

        [Test]
        public void Python_AnIndentWithNoBlockToBelongTo_IsReported()
        {
            Assert.AreEqual("[    ] Unexpected indent.", Python("x = 1\n    y = 2\n    z = 3\n"));
        }

        [Test]
        public void Python_AColonWithNothingIndentedAfterIt_IsReported()
        {
            Assert.AreEqual("[y] Expected an indented block.", Python("if x:\ny = 2\n"));
        }

        [Test]
        public void Python_AColonAtTheEndOfTheFile_IsReported()
        {
            Assert.AreEqual("[:] Expected an indented block after this colon.", Python("def f():\n"));
        }

        [Test]
        public void Python_AnUnindentToALevelThatWasNeverOpened_IsReported()
        {
            Assert.AreEqual("[  ] Unindent does not match any outer indentation level.", Python("if x:\n    y = 1\n  z = 2\n"));
        }

        [Test]
        public void Python_TabsAmongSpaces_AreWarnedAbout()
        {
            Assert.AreEqual("[\t] This line is indented with tabs, but the lines above use spaces.", Python("if x:\n        y = 1\n\tz = 2\n"));
        }

        [Test]
        public void Python_TabsAndSpacesInOneIndent_AreWarnedAbout()
        {
            Assert.AreEqual("[ \t] This line is indented with a mix of tabs and spaces.", Python("if x:\n \ty = 1\n"));
        }

        [Test]
        public void Python_Warnings_AreWarnings()
        {
            List<CodeDiagnostic> found = Run(Provider(PythonLanguage.Instance), "if x:\n \ty = 1\n");

            Assert.AreEqual(1, found.Count);
            Assert.AreEqual(DiagnosticSeverity.Warning, found[0].Severity);
            Assert.AreEqual(LexicalDiagnosticProvider.SourceName, found[0].Source);
        }

        private static string CSharp(string source)
        {
            return Describe(source, Run(Provider(CSharpLanguage.Instance), source));
        }

        private static string Python(string source)
        {
            return Describe(source, Run(Provider(PythonLanguage.Instance), source));
        }

        private static List<CodeDiagnostic> Run(IDiagnosticProvider provider, string source)
        {
            var found = new List<CodeDiagnostic>();

            provider.Analyze(new DocumentSnapshot(source), found, CancellationToken.None);

            return found;
        }

        private static string Describe(string source, List<CodeDiagnostic> diagnostics)
        {
            var builder = new StringBuilder();

            foreach (CodeDiagnostic diagnostic in diagnostics)
            {
                if (builder.Length > 0) builder.Append(" | ");

                builder.Append('[').Append(source, diagnostic.Span.Start, diagnostic.Span.Length).Append("] ").Append(diagnostic.Message);
            }

            return builder.ToString();
        }

        // The providers are internal to their languages, so they are reached the way the
        // editor reaches them: through a session.
        private static IDiagnosticProvider Provider(ICodeLanguage language)
        {
            var services = new Collector();

            language.Contribute(new CodeSessionContext(new CodeDocument()), services);

            Assert.IsNotNull(services.Provider, language.Id + " contributes no diagnostic provider.");

            return services.Provider;
        }

        #endregion

        #region Types

        private sealed class Collector : ICodeServiceCollection
        {
            public IDiagnosticProvider Provider;

            public void Add<T>(T service, int priority = 0) where T : class
            {
                if (service is IDiagnosticProvider provider) Provider = provider;
            }

            public int Remove<T>(System.Predicate<T> match) where T : class
            {
                return 0;
            }
        }

        #endregion
    }
}
