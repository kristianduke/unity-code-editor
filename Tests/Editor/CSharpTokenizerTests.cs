using Hitbox.Code.CSharp;
using NUnit.Framework;

namespace Hitbox.Code.Tests
{
    public sealed class CSharpTokenizerTests
    {
        #region Fields

        private const string Corpus =
            "using System;\n" +
            "\n" +
            "#if UNITY_EDITOR\n" +
            "namespace Demo\n" +
            "{\n" +
            "    /* A block comment\n" +
            "       over two lines. */\n" +
            "    public sealed class Thing : Base\n" +
            "    {\n" +
            "        private const string Path = @\"c:\\dir\n" +
            "            \"\"quoted\"\" still verbatim\";\n" +
            "\n" +
            "        public int Count => _items.Count; // trailing\n" +
            "\n" +
            "        public void Run(float scale = 1.5f)\n" +
            "        {\n" +
            "            var text = $\"{names[\"first\"]} of {Count}\";\n" +
            "            var raw = \"\"\"\n" +
            "                a \"quoted\" word\n" +
            "                \"\"\";\n" +
            "            char c = '\\n';\n" +
            "            var list = new List<int> { 1, 0x1F, 1_000 };\n" +
            "        }\n" +
            "    }\n" +
            "}\n" +
            "#endif\n";

        private static readonly string[] Fragments =
        {
            "/*", "*/", "\n", "//", "\"", "@\"", "\"\"\"", "$\"", "{", "}", "'", "#if ", "x", " ", "\\", "new ", "1.5f", ";"
        };

        #endregion

        #region Methods

        private static string Describe(string source)
        {
            return TokenTestUtility.Describe(CSharpTokenizer.Instance, source);
        }

        [Test]
        public void ClassDeclaration()
        {
            Assert.AreEqual(
                "Keyword:public Keyword:class Type:Foo Operator:: Identifier:Bar",
                Describe("public class Foo : Bar"));
        }

        [Test]
        public void ObjectCreation()
        {
            Assert.AreEqual(
                "Keyword:var Identifier:x Operator:= Keyword:new Type:List Operator:< Keyword:int Operator:> Punctuation:( Punctuation:) Punctuation:;",
                Describe("var x = new List<int>();"));

            Assert.AreEqual(
                "Keyword:new Keyword:int Punctuation:[ Number:4 Punctuation:]",
                Describe("new int[4]"));

            Assert.AreEqual("Keyword:record Keyword:struct Type:Point", Describe("record struct Point"));
        }

        [Test]
        public void CallsAndMembers()
        {
            Assert.AreEqual(
                "Function:Foo Punctuation:( Number:1 Punctuation:) Punctuation:; Identifier:x Punctuation:. Function:Bar Punctuation:( Punctuation:) Punctuation:;",
                Describe("Foo(1); x.Bar();"));

            Assert.AreEqual(
                "Identifier:a Operator:?? Identifier:b Operator:? Punctuation:. Identifier:c",
                Describe("a ?? b?.c"));
        }

        [Test]
        public void LineComments()
        {
            Assert.AreEqual("Comment:// note", Describe("// note"));

            Assert.AreEqual(
                "Identifier:x Operator:= Number:1 Punctuation:; Comment:// note",
                Describe("x = 1; // note"));

            Assert.AreEqual("Identifier:x Operator:= Comment://c", Describe("x=//c"));
        }

        [Test]
        public void BlockComments()
        {
            Assert.AreEqual("Identifier:a Comment:/* c */ Identifier:b", Describe("a /* c */ b"));

            Assert.AreEqual(
                "Identifier:a Comment:/* one | Comment:two */ Identifier:b",
                Describe("a /* one\ntwo */ b"));

            Assert.AreNotEqual(default(LineState), TokenTestUtility.EndState(CSharpTokenizer.Instance, "/* open"));
            Assert.AreEqual(default(LineState), TokenTestUtility.EndState(CSharpTokenizer.Instance, "/* open\nstill\n*/"));
        }

        [Test]
        public void Preprocessor_OnlyAtTheStartOfALine()
        {
            Assert.AreEqual("Preprocessor:#if UNITY_EDITOR", Describe("#if UNITY_EDITOR"));
            Assert.AreEqual("Preprocessor:#endif", Describe("  #endif"));
            Assert.AreEqual("Identifier:x Error:# Identifier:y", Describe("x # y"));
        }

        [Test]
        public void RegularStrings()
        {
            Assert.AreEqual(
                "Identifier:s Operator:= String:\"a\\\"b\" Punctuation:;",
                Describe("s = \"a\\\"b\";"));

            Assert.AreEqual("String:\"\" Punctuation:;", Describe("\"\";"));

            // An unterminated string ends with its line and says so; the next line is code again.
            Assert.AreEqual("UnterminatedString:\"open | Identifier:x", Describe("\"open\nx"));
            Assert.AreEqual("Identifier:c Operator:= UnterminatedString:' Punctuation:;", Describe("c = ';"));
            Assert.AreEqual(TokenKind.String, TokenKind.UnterminatedString.Fallback);
        }

        [Test]
        public void VerbatimStrings()
        {
            Assert.AreEqual("String:@\"c:\\dir\"\"x\"", Describe("@\"c:\\dir\"\"x\""));

            Assert.AreEqual(
                "Identifier:s Operator:= String:@\"one | String:two\" Punctuation:;",
                Describe("s = @\"one\ntwo\";"));
        }

        [Test]
        public void InterpolatedString_KeepsQuotesInsideHoles()
        {
            Assert.AreEqual("String:$\"{d[\"k\"]} ok\" Punctuation:;", Describe("$\"{d[\"k\"]} ok\";"));
            Assert.AreEqual("String:$\"{{literal}}\" Punctuation:;", Describe("$\"{{literal}}\";"));
            Assert.AreEqual("String:$@\"a\"\"b\" Punctuation:;", Describe("$@\"a\"\"b\";"));
        }

        [Test]
        public void RawStrings()
        {
            Assert.AreEqual(
                "Keyword:var Identifier:s Operator:= String:\"\"\"a \"quoted\" b\"\"\" Punctuation:;",
                Describe("var s = \"\"\"a \"quoted\" b\"\"\";"));

            Assert.AreEqual(
                "String:\"\"\" | String:x \"\" y | String:\"\"\" Punctuation:;",
                Describe("\"\"\"\nx \"\" y\n\"\"\";"));
        }

        [Test]
        public void CharLiterals()
        {
            Assert.AreEqual(
                "Identifier:c Operator:= String:'a' Punctuation:; Identifier:d Operator:= String:'\\n' Punctuation:;",
                Describe("c = 'a'; d = '\\n';"));
        }

        [Test]
        public void Numbers()
        {
            Assert.AreEqual(
                "Number:1_000 Number:0x1F Number:1.5f Number:1e-3 Number:1 Punctuation:. Function:ToString Punctuation:( Punctuation:)",
                Describe("1_000 0x1F 1.5f 1e-3 1.ToString()"));
        }

        [Test]
        public void VerbatimIdentifier_IsNotAKeyword()
        {
            Assert.AreEqual("Identifier:@class Operator:= Number:1", Describe("@class = 1"));
        }

        [Test]
        public void Corpus_IsWellFormed()
        {
            TokenTestUtility.AssertWellFormed(CSharpTokenizer.Instance, Corpus);
        }

        [Test]
        public void Corpus_EndsInTheInitialState()
        {
            Assert.AreEqual(default(LineState), TokenTestUtility.EndState(CSharpTokenizer.Instance, Corpus));
        }

        [Test]
        public void IncrementalTokens_MatchAFullPass([Values(1, 2, 3, 4, 5)] int seed)
        {
            TokenTestUtility.AssertIncrementalMatchesFull(CSharpTokenizer.Instance, Corpus, Fragments, seed, 250);
        }

        #endregion
    }
}
