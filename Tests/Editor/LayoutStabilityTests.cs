using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Hitbox.Code.Tests
{
    /// <summary>
    /// Editors laid out next to each other must settle: an editor that sized itself from the
    /// space it was given once kept two editors in a row resizing each other, and Unity gave up
    /// with "Layout update failed to stabilize". The test framework fails a test on that error.
    /// </summary>
    public sealed class LayoutStabilityTests
    {
        #region Fields

        private const string CSharp = "public class Mover\n{\n    void Update()\n    {\n        if (x)\n        {\n            y();\n        }\n    }\n}";
        private const string Python = "class Spinner:\n    def update(self, dt):\n        if self.angle > 360:\n            self.angle -= 360\n\nprint('ready')";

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
        public IEnumerator TwoEditorsInARow_Settle()
        {
            VisualElement row = Row();
            var left = new CodeEditorElement { LanguageId = "csharp", Text = CSharp };
            var right = new CodeEditorElement { LanguageId = "python", Text = Python };

            left.style.width = 380f;
            row.Add(left);
            row.Add(right);

            yield return Settle(row, left, right);
        }

        [UnityTest]
        public IEnumerator TwoGrowingEditorsInARow_SettleAndShareTheWidth()
        {
            VisualElement row = Row();
            var left = new CodeEditorElement { LanguageId = "csharp", Text = CSharp };
            var right = new CodeEditorElement { LanguageId = "python", Text = Python + "\n# " + new string('x', 200) };

            row.Add(left);
            row.Add(right);

            yield return Settle(row, left, right);

            // A long line is scrolled to, not made room for: it must not take the other
            // editor's share of the row.
            Assert.AreEqual(left.layout.width, right.layout.width, 2f);
        }

        private VisualElement Row()
        {
            _host = ScriptableObject.CreateInstance<HostWindow>();
            _host.ShowPopup();
            _host.position = new Rect(100f, 100f, 760f, 400f);

            var row = new VisualElement();

            row.style.flexDirection = FlexDirection.Row;
            row.style.flexGrow = 1f;
            _host.rootVisualElement.Add(row);

            return row;
        }

        private static IEnumerator Settle(VisualElement row, CodeEditorElement left, CodeEditorElement right)
        {
            for (var frame = 0; frame < 30; frame++)
            {
                left.Tick();
                right.Tick();
                yield return null;
            }

            Rect before = right.layout;

            for (var frame = 0; frame < 10; frame++)
            {
                left.Tick();
                right.Tick();
                yield return null;
            }

            Assert.AreEqual(before, right.layout, "the editors are still resizing each other");
            Assert.LessOrEqual(left.layout.width + right.layout.width, row.layout.width + 1f, "the editors overflow their row");
        }

        #endregion

        #region Types

        private sealed class HostWindow : EditorWindow
        {
        }

        #endregion
    }
}
