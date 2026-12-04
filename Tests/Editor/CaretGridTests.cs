using System;
using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Hitbox.Code.Tests
{
    /// <summary>
    /// The monospaced grid the editor places things on before Unity 6000.3, checked against
    /// where the text field really draws its caret.
    /// </summary>
    public sealed class CaretGridTests
    {
        #region Fields

        // Ends with a long line deep in the text, where a small error in the character width
        // or line height has added up.
        private static readonly string Source =
            "def f(x):\n    return x + 1\n\nclass Pointer:\n    pass\n" +
            "a = 1\nb = 2\nc = 3\nd = 4\ne = 5\n" +
            "total = first_value + second_value + third_value + fourth_value + fifth_value_here";

        private EditorWindow _host;

        #endregion

        #region Methods

        [TearDown]
        public void TearDown()
        {
            if (_host != null) _host.Close();

            _host = null;
        }

        [UnityTest]
        public IEnumerator GridCaretPosition_MatchesWhereTheFieldDrawsTheCaret()
        {
            _host = ScriptableObject.CreateInstance<HostWindow>();
            _host.ShowPopup();
            _host.position = new Rect(100f, 100f, 500f, 300f);

            var editor = new CodeEditorElement { Text = Source, LanguageId = "python" };

            _host.rootVisualElement.Add(editor);

            for (var frame = 0; frame < 10; frame++) yield return null;

            ITextSelection selection = editor.Field.textSelection;
            var checkedAny = false;

            int last = Source.LastIndexOf('\n') + 1;

            foreach (int offset in new[] { 0, 4, 9, 14, 20, 27, 28, 35, 43, last, last + 40, Source.Length })
            {
                editor.Select(offset, offset);

                for (var frame = 0; frame < 3; frame++)
                {
                    editor.Tick();
                    yield return null;
                }

                Vector2 actual = selection.cursorPosition;

                if (float.IsNaN(actual.x) || float.IsNaN(actual.y))
                {
                    Assert.Inconclusive("The field drew no caret: the window was given no layout.");
                }

                Vector2 grid = editor.GetGridCaretPosition(offset);

                Debug.Log($"Caret at {offset}: field {actual}, grid {grid}");
                Assert.AreEqual(actual.x, grid.x, 0.75f, "x of offset " + offset);
                Assert.AreEqual(actual.y, grid.y, 1f, "y of offset " + offset);
                checkedAny = true;
            }

            Assert.IsTrue(checkedAny);
        }

        #endregion

        #region Types

        private sealed class HostWindow : EditorWindow
        {
        }

        #endregion
    }
}
