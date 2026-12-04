using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Hitbox.Code.Tests
{
    /// <summary>
    /// Completion: which entries fit what was typed, what the built-in providers offer, and
    /// how the list behaves in an editor that is in a panel.
    /// </summary>
    public sealed class CompletionTests
    {
        #region Fields

        private HostWindow _host;

        #endregion

        #region Methods

        [TearDown]
        public void TearDown()
        {
            if (_host != null) _host.Close();

            _host = null;
        }

        [Test]
        public void FindWordStart_GoesBackOverLettersDigitsAndUnderscores()
        {
            var document = new CodeDocument("foo.bar_2 = x");

            Assert.AreEqual(4, CompletionMatching.FindWordStart(document, 9));
            Assert.AreEqual(4, CompletionMatching.FindWordStart(document, 6));
            Assert.AreEqual(0, CompletionMatching.FindWordStart(document, 3));
            Assert.AreEqual(10, CompletionMatching.FindWordStart(document, 10));
            Assert.AreEqual(0, CompletionMatching.FindWordStart(document, 0));
            Assert.AreEqual(12, CompletionMatching.FindWordStart(document, 999));
        }

        [Test]
        public void Filter_KeepsWhatStartsWithWhatWasTyped_SameCaseFirst()
        {
            List<string> found = Filter("pr", "Print", "print", "property", "repr", "apr");

            CollectionAssert.AreEqual(new[] { "print", "property", "Print" }, found);
        }

        [Test]
        public void Filter_FindsLettersInOrder_AfterThePrefixMatches()
        {
            List<string> found = Filter("gc", "GetComponent", "gc_collect", "magic", "Cog");

            CollectionAssert.AreEqual(new[] { "gc_collect", "GetComponent" }, found);
        }

        [Test]
        public void Filter_NothingTyped_KeepsEverything_ByPriorityThenName()
        {
            var items = new List<CompletionItem>
            {
                new CompletionItem("zeta", CompletionKind.Text),
                new CompletionItem("alpha", CompletionKind.Text),
                new CompletionItem("mid", CompletionKind.Text, null, null, 5)
            };

            var output = new List<CompletionItem>();

            CompletionMatching.Filter(items, string.Empty, output);

            CollectionAssert.AreEqual(new[] { "mid", "alpha", "zeta" }, Labels(output));
        }

        [Test]
        public void Filter_AnEntryOfferedTwice_IsListedOnce_AsTheOneThatKnowsMore()
        {
            var items = new List<CompletionItem>
            {
                new CompletionItem("print", CompletionKind.Text, null, null, -10),
                new CompletionItem("print", CompletionKind.Function),
                new CompletionItem("print", CompletionKind.Text, null, null, -10)
            };

            var output = new List<CompletionItem>();

            CompletionMatching.Filter(items, "p", output);

            Assert.AreEqual(1, output.Count);
            Assert.AreEqual(CompletionKind.Function, output[0].Kind);
        }

        [Test]
        public void Filter_NothingFits_GivesNothing()
        {
            Assert.AreEqual(0, Filter("xyz", "print", "x").Count);
        }

        [Test]
        public void WordList_OffersItsWords_ButNotAfterADot()
        {
            var provider = new WordListCompletionProvider(new[] { "if", "else", null, string.Empty }, CompletionKind.Keyword);

            Assert.AreEqual(2, Offer(provider, "x = i", 5).Count);
            Assert.AreEqual(0, Offer(provider, "x.i", 3).Count);
            Assert.AreEqual(0, Offer(provider, "x.", 2).Count);

            provider.OfferAfterDot = true;

            Assert.AreEqual(2, Offer(provider, "x.i", 3).Count);
        }

        [Test]
        public void DocumentWords_OffersTheNamesInTheText_OnceEach()
        {
            var provider = new DocumentWordCompletionProvider();

            List<CompletionItem> found = Offer(provider, "total = count + count\n# a 42 x9 9x\nto", 37);

            // Not "to", which is being typed; not "a", too short; not "42" or "9x", numbers.
            CollectionAssert.AreEquivalent(new[] { "total", "count", "x9" }, Labels(found));
        }

        [Test]
        public void InAnEditor_TheListShowsWhatFits_AndAcceptingReplacesWhatWasTyped()
        {
            CodeEditorElement editor = Host("value = 1\nwh", "python");

            editor.Select(12, 12);
            editor.ShowCompletions();

            Settle(editor);

            Assert.IsTrue(editor.IsCompletionOpen);
            Assert.AreEqual("while", editor.Completions[0].Label);
            Assert.AreEqual(0, editor.SelectedCompletion);

            Assert.IsTrue(editor.AcceptCompletion());
            Assert.AreEqual("value = 1\nwhile", editor.Text);
            Assert.AreEqual(15, editor.Selection.Caret);
            Assert.IsFalse(editor.IsCompletionOpen);
        }

        [Test]
        public void InAnEditor_NamesFromTheDocumentAreOffered()
        {
            CodeEditorElement editor = Host("player_speed = 3\nprint(pl)", "python");

            editor.Select(25, 25);
            editor.ShowCompletions();

            Settle(editor);

            CollectionAssert.Contains(Labels(editor.Completions), "player_speed");
        }

        [Test]
        public void InAnEditor_TypingAName_OpensTheList_AndTypingOnNarrowsIt()
        {
            CodeEditorElement editor = Host(string.Empty, "python");

            Type(editor, 'i');
            Settle(editor);

            Assert.IsTrue(editor.IsCompletionOpen);

            int before = editor.Completions.Count;

            Type(editor, 'm');
            Settle(editor);

            Assert.IsTrue(editor.IsCompletionOpen);
            Assert.Less(editor.Completions.Count, before);
            Assert.AreEqual("import", editor.Completions[0].Label);
        }

        [Test]
        public void InAnEditor_TypingInAComment_OrANumber_DoesNotOpenTheList()
        {
            CodeEditorElement editor = Host("# note ", "python");

            editor.Select(7, 7);

            Type(editor, 'i');
            Settle(editor);

            Assert.IsFalse(editor.IsCompletionOpen);

            editor.Text = "x = ";
            editor.Select(4, 4);

            Type(editor, '4');
            Settle(editor);

            Assert.IsFalse(editor.IsCompletionOpen);
        }

        [Test]
        public void InAnEditor_AutoCompleteOff_OnlyOpensWhenAsked()
        {
            CodeEditorElement editor = Host(string.Empty, "python");

            editor.AutoComplete = false;

            Type(editor, 'i');
            Settle(editor);

            Assert.IsFalse(editor.IsCompletionOpen);

            editor.ShowCompletions();
            Settle(editor);

            Assert.IsTrue(editor.IsCompletionOpen);
        }

        [Test]
        public void InAnEditor_MovingTheCaretOffTheName_ClosesTheList()
        {
            CodeEditorElement editor = Host("x = 1\nwh", "python");

            editor.Select(8, 8);
            editor.ShowCompletions();

            Settle(editor);

            Assert.IsTrue(editor.IsCompletionOpen);

            editor.Select(0, 0);
            editor.Tick();

            Assert.IsFalse(editor.IsCompletionOpen);
        }

        [Test]
        public void InAnEditor_SelectingAnotherEntry_AcceptsThatOne()
        {
            CodeEditorElement editor = Host("i", "python");

            editor.Select(1, 1);
            editor.ShowCompletions();

            Settle(editor);

            Assert.Greater(editor.Completions.Count, 1);

            string second = editor.Completions[1].Label;

            editor.SelectCompletion(1);

            Assert.AreEqual(1, editor.SelectedCompletion);
            Assert.IsTrue(editor.AcceptCompletion());
            Assert.AreEqual(second, editor.Text);
        }

        [Test]
        public void InAnEditor_ThatIsReadOnly_TheListDoesNotOpen()
        {
            CodeEditorElement editor = Host("wh", "python");

            editor.IsReadOnly = true;
            editor.Select(2, 2);
            editor.ShowCompletions();

            Settle(editor);

            Assert.IsFalse(editor.IsCompletionOpen);
        }

        [Test]
        public void InAnEditor_WhenTheOnlyEntryIsAlreadyTyped_ThereIsNoList()
        {
            CodeEditorElement editor = Host("while", "python");

            editor.Select(5, 5);
            editor.ShowCompletions();

            Settle(editor);

            Assert.IsFalse(editor.IsCompletionOpen);
        }

        // Puts a character in as typing does: the key is noted first, the text follows.
        private static void Type(CodeEditorElement editor, char character)
        {
            int caret = editor.Selection.Caret;

            editor.NoteTyped(character);
            editor.Document.Apply(new TextChange(caret, 0, character.ToString()));
            editor.Select(caret + 1, caret + 1);
        }

        // Names in the document are gathered on another thread; give them time to come back.
        private static void Settle(CodeEditorElement editor)
        {
            for (var i = 0; i < 40; i++)
            {
                editor.Tick();

                Thread.Sleep(5);
            }
        }

        private static List<string> Filter(string typed, params string[] labels)
        {
            var items = new List<CompletionItem>();

            foreach (string label in labels) items.Add(new CompletionItem(label, CompletionKind.Text));

            var output = new List<CompletionItem>();

            CompletionMatching.Filter(items, typed, output);

            return Labels(output);
        }

        private static List<CompletionItem> Offer(ICompletionProvider provider, string text, int offset)
        {
            var output = new List<CompletionItem>();

            provider.GetCompletions(new CodeDocument(text).Snapshot(), offset, output, CancellationToken.None);

            return output;
        }

        private static List<string> Labels(IReadOnlyList<CompletionItem> items)
        {
            var labels = new List<string>();

            for (var i = 0; i < items.Count; i++) labels.Add(items[i].Label);

            return labels;
        }

        private CodeEditorElement Host(string text, string languageId)
        {
            _host = ScriptableObject.CreateInstance<HostWindow>();
            _host.ShowPopup();
            _host.position = new Rect(100f, 100f, 400f, 300f);

            var editor = new CodeEditorElement { Text = text, LanguageId = languageId };

            _host.rootVisualElement.Add(editor);

            return editor;
        }

        #endregion

        #region Types

        private sealed class HostWindow : EditorWindow
        {
        }

        #endregion
    }
}
