using Hitbox.Code.CSharp;
using Hitbox.Code.Python;
using NUnit.Framework;

namespace Hitbox.Code.Tests
{
    /// <summary>
    /// The console's "is this statement finished?" check, and what Enter does to the indent.
    /// </summary>
    public sealed class EditingRulesTests
    {
        #region Methods

        [TestCase("", ReplInputState.Complete)]
        [TestCase("   ", ReplInputState.Complete)]
        [TestCase("x = 1", ReplInputState.Complete)]
        [TestCase("# just a comment", ReplInputState.Complete)]
        [TestCase("print(", ReplInputState.Incomplete)]
        [TestCase("x = (1,\n2)", ReplInputState.Complete)]
        [TestCase("x = [\n1,\n", ReplInputState.Incomplete)]
        [TestCase("d = {'a': 1}", ReplInputState.Complete)]
        [TestCase("x[1:]", ReplInputState.Complete)]
        [TestCase("s = 'a:'", ReplInputState.Complete)]
        [TestCase("def f():", ReplInputState.Incomplete)]
        [TestCase("if x:  # why", ReplInputState.Incomplete)]
        [TestCase("def f():\n    return 1", ReplInputState.Incomplete)]
        [TestCase("def f():\n    return 1\n", ReplInputState.Complete)]
        [TestCase("def f():\n    return 1\n    ", ReplInputState.Complete)]
        [TestCase("if x:\n    pass\n# not a blank line", ReplInputState.Incomplete)]
        [TestCase("class A:\n    def f(self):\n        pass\n", ReplInputState.Complete)]
        [TestCase("for i in range(3): print(i)", ReplInputState.Complete)]
        [TestCase("s = '''abc", ReplInputState.Incomplete)]
        [TestCase("s = '''abc\n'''", ReplInputState.Complete)]
        [TestCase("s = '''if x:\n'''", ReplInputState.Complete)]
        [TestCase("x = 1 + \\", ReplInputState.Incomplete)]
        [TestCase("s = 'ab\\", ReplInputState.Incomplete)]
        [TestCase("@decorator", ReplInputState.Incomplete)]
        [TestCase("@decorator\ndef f():\n    pass\n", ReplInputState.Complete)]
        [TestCase("x = )", ReplInputState.Complete)]
        [TestCase("def f():\r\n    pass\r\n", ReplInputState.Complete)]
        public void PythonInput(string pending, ReplInputState expected)
        {
            Assert.AreEqual(expected, PythonInputScanner.Check(pending));
        }

        [TestCase("x = 1", "")]
        [TestCase("    x = 1", "    ")]
        [TestCase("def f():", "    ")]
        [TestCase("    if x:", "        ")]
        [TestCase("if x:  # why", "    ")]
        [TestCase("    return x", "")]
        [TestCase("        pass", "    ")]
        [TestCase("    raise ValueError('no')", "")]
        [TestCase("foo(", "    ")]
        [TestCase("    return (1,", "        ")]
        [TestCase("x = [1, 2]", "")]
        [TestCase("x = {'a': 1}", "")]
        [TestCase("    ", "    ")]
        [TestCase("", "")]
        [TestCase("s = '''abc", "")]
        [TestCase("s = '''\n    still inside:", "    ")]
        [TestCase("returned = 1", "")]
        public void PythonIndent_AtEndOfText(string text, string expected)
        {
            var snapshot = new DocumentSnapshot(text);

            Assert.AreEqual(expected, PythonIndentation.Instance.GetNewLineIndent(snapshot, text.Length, IndentOptions.Default));
        }

        [Test]
        public void PythonIndent_UsesOnlyTheTextLeftOfTheCaret()
        {
            var snapshot = new DocumentSnapshot("def f(): pass");

            Assert.AreEqual("    ", PythonIndentation.Instance.GetNewLineIndent(snapshot, 8, IndentOptions.Default));
            Assert.AreEqual(string.Empty, PythonIndentation.Instance.GetNewLineIndent(snapshot, 3, IndentOptions.Default));
        }

        [Test]
        public void PythonIndent_WithTabs()
        {
            var tabs = new IndentOptions(true, 4, 4);

            Assert.AreEqual("\t\t", PythonIndentation.Instance.GetNewLineIndent(new DocumentSnapshot("\tif x:"), 6, tabs));
            Assert.AreEqual("\t", PythonIndentation.Instance.GetNewLineIndent(new DocumentSnapshot("\t\treturn"), 8, tabs));
        }

        [Test]
        public void PythonIndent_OnALaterLine()
        {
            const string text = "def f():\n    x = 1\n    if x:";

            Assert.AreEqual("        ", PythonIndentation.Instance.GetNewLineIndent(new DocumentSnapshot(text), text.Length, IndentOptions.Default));
        }

        [TestCase("void F() {", "    ")]
        [TestCase("    if (x)", "    ")]
        [TestCase("    Foo(a,", "        ")]
        [TestCase("}", "")]
        [TestCase("    } else {", "        ")]
        [TestCase("    var a = new[] { 1, 2 };", "    ")]
        [TestCase("    /* open", "    ")]
        [TestCase("    var s = \"{\";", "    ")]
        [TestCase("    // {", "    ")]
        public void CSharpIndent_AtEndOfText(string text, string expected)
        {
            var snapshot = new DocumentSnapshot(text);

            Assert.AreEqual(expected, CSharpIndentation.Instance.GetNewLineIndent(snapshot, text.Length, IndentOptions.Default));
        }

        #endregion
    }
}
