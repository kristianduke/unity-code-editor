using Hitbox.Code.Editor;
using UnityEditor;
using UnityEngine.UIElements;

namespace Hitbox.Code.CSharp.Editor
{
    /// <summary>
    /// Shows a script in an editor where Unity's Inspector shows read-only text.
    /// </summary>
    /// <remarks>
    /// This whole assembly compiles only while the scripting define symbol
    /// <c>HITBOX_CODE_SCRIPT_INSPECTOR</c> is set, which is what makes the feature safe to
    /// offer: switching it off removes this class, and Unity falls back to its own Inspector
    /// with nothing left behind. See <see cref="ScriptInspectorSetting"/>.
    /// <para>
    /// Only the text part of the Inspector is replaced. The header and the import settings
    /// above it, default references included, are still Unity's.
    /// </para>
    /// </remarks>
    [CustomEditor(typeof(MonoScript))]
    internal sealed class MonoScriptCodeInspector : UnityEditor.Editor
    {
        #region Methods

        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();
            string path = AssetDatabase.GetAssetPath(target);

            // A script compiled into a DLL has no text of its own to show.
            AssetFileSource source = CodeEditorWindow.CanOpen(path) ? AssetFileSource.FromPath(path) : null;

            if (source == null)
            {
                root.Add(new HelpBox("This script is part of a compiled assembly, so there is no source text to edit.", HelpBoxMessageType.Info));

                return root;
            }

            root.Add(CodeEditorHost.CreateForInspector(source));

            return root;
        }

        #endregion
    }
}
