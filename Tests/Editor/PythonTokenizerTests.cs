using Hitbox.Code.Python;
using NUnit.Framework;

namespace Hitbox.Code.Tests
{
    public sealed class PythonTokenizerTests
    {
        #region Fields

        private const string Corpus =
            "import math\n" +
            "\n" +
            "@decorator\n" +
            "class Shape(Base):\n" +
            "    \"\"\"A shape.\n" +
            "    Second line of the docstring.\"\"\"\n" +
            "\n" +
            "    def area(self, scale=1.5):\n" +
            "        # comment with a ' quote\n" +
            "        text = 'it\\'s' + f\"{scale}\"\n" +
            "        return math.pi * self.r ** 2 if scale else None\n" +
            "\n" +
            "values = [1, 0x1F, 1e-3, .5]\n" +
            "print(len(values))\n";

        private static readonly string[] Fragments =
        {
            "'''", "\"\"\"", "\n", "#", "'", "\"", "(", ")", "def ", "x", " ", "\\", "\n    ", ":", "1.5", "@", "class "
        };

        #endregion

        #region Methods

        private static string Describe(string source)
        {
            return TokenTestUtility.Describe(PythonTokenizer.Instance, source);
        }

        [Test]
        public void FunctionDefinition()
        {
            Assert.AreEqual(
                "Keyword:def Function:foo Punctuation:( Identifier:x Punctuation:) Punctuation::",
                Describe("def foo(x):"));
        }

        [Test]
        public void ClassDefinition()
        {
            Assert.AreEqual(
                "Keyword:class Type:Foo Punctuation:( Identifier:Base Punctuation:) Punctuation::",
                Describe("class Foo(Base):"));
        }

        [Test]
        public void NumbersOperatorsAndComment()
        {
            Assert.AreEqual(
                "Identifier:x Operator:= Number:1.5e-3 Operator:+ Number:0xFF Comment:# note",
                Describe("x = 1.5e-3 + 0xFF # note"));

            Assert.AreEqual("Identifier:y Operator:= Number:.5", Describe("y = .5"));
        }

        [Test]
        public void BuiltinsAndCalls()
        {
            Assert.AreEqual(
                "Builtin:print Punctuation:( Builtin:len Punctuation:( Identifier:s Punctuation:) Punctuation:)",
                Describe("print(len(s))"));

            Assert.AreEqual("Function:foo Punctuation:( Number:1 Punctuation:)", Describe("foo (1)"));
            Assert.AreEqual("Identifier:foo Operator:= Number:1", Describe("foo = 1"));
        }

        [Test]
        public void NameAfterDot_IsNeverABuiltinOrKeyword()
        {
            Assert.AreEqual(
                "Identifier:obj Punctuation:. Function:print Punctuation:( Number:1 Punctuation:)",
                Describe("obj.print(1)"));

            Assert.AreEqual("Identifier:a Punctuation:. Identifier:len", Describe("a.len"));
        }

        [Test]
        public void KeywordConstants()
        {
            Assert.AreEqual("Keyword:return Keyword:None", Describe("return None"));
        }

        [Test]
        public void Decorator_OnlyAtTheStartOfALine()
        {
            Assert.AreEqual("Decorator:@app.route", Describe("  @app.route"));
            Assert.AreEqual("Identifier:a Operator:@ Identifier:b", Describe("a @ b"));
        }

        [Test]
        public void Strings_WithEscapesAndPrefixes()
        {
            Assert.AreEqual(
                "Identifier:s Operator:= String:'it\\'s' Operator:+ String:\"x\"",
                Describe("s = 'it\\'s' + \"x\""));

            Assert.AreEqual("String:rb\"\\d\" String:f'{x}'", Describe("rb\"\\d\" f'{x}'"));
        }

        [Test]
        public void TripleQuotedString_SpansLines()
        {
            Assert.AreEqual(
                "Identifier:x Operator:= String:'''a | String:b''' | Identifier:y",
                Describe("x = '''a\nb'''\ny"));

            Assert.AreNotEqual(default(LineState), TokenTestUtility.EndState(PythonTokenizer.Instance, "s = \"\"\"open"));
            Assert.AreEqual(default(LineState), TokenTestUtility.EndState(PythonTokenizer.Instance, "s = \"\"\"open\nclosed\"\"\""));
        }

        [Test]
        public void TripleQuotedString_IsNotClosedByTheOtherQuote()
        {
            Assert.AreEqual(
                "String:'''a \"\"\" b | String:c''' Identifier:d",
                Describe("'''a \"\"\" b\nc''' d"));
        }

        [Test]
        public void SingleQuotedString_ContinuesOnlyAfterABackslash()
        {
            Assert.AreEqual(
                "Identifier:s Operator:= String:'ab\\ | String:cd'",
                Describe("s = 'ab\\\ncd'"));

            Assert.AreEqual(
                "Identifier:s Operator:= UnterminatedString:'abc | Identifier:x",
                Describe("s = 'abc\nx"));

            // Carried over a line by a backslash and still not closed.
            Assert.AreEqual(
                "Identifier:s Operator:= String:'ab\\ | UnterminatedString:cd | Identifier:x",
                Describe("s = 'ab\\\ncd\nx"));
        }

        [Test]
        public void UnknownCharacter_IsAnError()
        {
            Assert.AreEqual("Identifier:a Error:$ Identifier:b", Describe("a $ b"));
        }

        [Test]
        public void EmptyAndBlankLines_HaveNoTokens()
        {
            Assert.AreEqual(" | ", Describe("\n   "));
        }

        [Test]
        public void Corpus_IsWellFormed()
        {
            TokenTestUtility.AssertWellFormed(PythonTokenizer.Instance, Corpus);
        }

        [Test]
        public void IncrementalTokens_MatchAFullPass([Values(1, 2, 3, 4, 5)] int seed)
        {
            TokenTestUtility.AssertIncrementalMatchesFull(PythonTokenizer.Instance, Corpus, Fragments, seed, 250);
        }

        #endregion
    }
}
