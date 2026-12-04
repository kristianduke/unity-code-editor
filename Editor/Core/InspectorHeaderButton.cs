using UnityEditor;
using UnityEngine;

namespace Hitbox.Code.Editor
{
    /// <summary>
    /// Adds an "Open in Code Editor" button to the Inspector header of any asset the code
    /// editor has a language for.
    /// </summary>
    /// <remarks>
    /// This is how a script reaches the code editor without Unity's own script Inspector being
    /// replaced: the header is Unity's, and <see cref="UnityEditor.Editor.finishedDefaultHeaderGUI"/>
    /// is the supported way to add to it. It can be switched off in Project Settings.
    /// </remarks>
    internal static class InspectorHeaderButton
    {
        #region Fields

        private static readonly GUIContent Content = new GUIContent("Open in Code Editor", "Edit this file in the Hitbox Code editor window");

        #endregion

        #region Methods

        [InitializeOnLoadMethod]
        private static void Register()
        {
            UnityEditor.Editor.finishedDefaultHeaderGUI -= OnHeaderGUI;
            UnityEditor.Editor.finishedDefaultHeaderGUI += OnHeaderGUI;
        }

        private static void OnHeaderGUI(UnityEditor.Editor editor)
        {
            if (editor == null || editor.targets == null || editor.targets.Length != 1 || editor.target == null) return;
            if (!CodeEditorSettings.instance.ShowHeaderButton) return;

            string path = AssetDatabase.GetAssetPath(editor.target);

            if (!CodeEditorWindow.CanOpen(path)) return;

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();

                if (GUILayout.Button(Content, EditorStyles.miniButton)) CodeEditorWindow.Open(path);
            }
        }

        #endregion
    }
}
