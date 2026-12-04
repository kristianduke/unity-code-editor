using System;
using System.IO;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code.Editor
{
    /// <summary>
    /// A window that edits one text asset of the project: a script, a Python file, or anything
    /// else that is text.
    /// </summary>
    /// <remarks>
    /// Each file gets a window of its own, docked beside the others. The window remembers its
    /// file by GUID, so it comes back showing the same file, the same unsaved edits and the
    /// same caret after a recompile or a restart of the Editor.
    /// </remarks>
    public sealed class CodeEditorWindow : EditorWindow
    {
        #region Fields

        private const string MenuPath = "Window/Hitbox/Code Editor";
        private const string EmptyClassName = "hb-code-window__empty";
        private const string WindowTitle = "Code Editor";

        [SerializeField] private string _guid;

        [NonSerialized] private CodeEditorHost _host;
        [NonSerialized] private VisualElement _empty;
        [NonSerialized] private int _pendingLine = -1;

        #endregion

        #region Properties

        /// <summary>The GUID of the asset being edited, or null when the window is empty.</summary>
        public string AssetGuid => string.IsNullOrEmpty(_guid) ? null : _guid;

        /// <summary>The editor and its frame. Null until the window has built its interface.</summary>
        public CodeEditorHost Host => _host;

        #endregion

        #region Methods

        /// <summary>
        /// True when the asset at a project path is a file in a language the code editor knows.
        /// </summary>
        public static bool CanOpen(string assetPath)
        {
            return !string.IsNullOrEmpty(assetPath) && CodeLanguageRegistry.FromPath(assetPath) != null && File.Exists(assetPath);
        }

        /// <summary>
        /// Shows an asset in a code editor window, bringing its window forward if it already
        /// has one. Any text file can be opened; one in an unknown language is shown as plain
        /// text.
        /// </summary>
        /// <param name="assetPath">The asset's project path, such as <c>Assets/Scripts/Player.cs</c>.</param>
        /// <param name="line">A line to put the caret on, counted from one, or anything less to leave it.</param>
        /// <returns>The window, or null when there is no such asset.</returns>
        public static CodeEditorWindow Open(string assetPath, int line = -1)
        {
            AssetFileSource source = AssetFileSource.FromPath(assetPath);

            if (source == null) return null;

            CodeEditorWindow window = null;
            CodeEditorWindow spare = null;

            foreach (CodeEditorWindow open in Resources.FindObjectsOfTypeAll<CodeEditorWindow>())
            {
                if (open._guid == source.Guid) window = open;
                else if (string.IsNullOrEmpty(open._guid)) spare = open;
            }

            if (window == null)
            {
                window = spare != null ? spare : CreateWindow<CodeEditorWindow>(typeof(CodeEditorWindow));
                window._guid = source.Guid;
                window.Load();
            }

            window.Show();
            window.Focus();
            window.GoToLine(line);

            return window;
        }

        /// <summary>Shows an asset in a code editor window.</summary>
        public static CodeEditorWindow Open(UnityEngine.Object asset, int line = -1)
        {
            return asset != null ? Open(AssetDatabase.GetAssetPath(asset), line) : null;
        }

        public override void SaveChanges()
        {
            if (_host != null && _host.IsDirty && !_host.Save()) return;

            base.SaveChanges();
        }

        public override void DiscardChanges()
        {
            _host?.Revert();

            base.DiscardChanges();
        }

        [MenuItem(MenuPath, priority = 2200)]
        private static void OpenFromMenu()
        {
            string selected = Selection.activeObject != null ? AssetDatabase.GetAssetPath(Selection.activeObject) : null;

            if (CanOpen(selected))
            {
                Open(selected);
                return;
            }

            CodeEditorWindow window = CreateWindow<CodeEditorWindow>(typeof(CodeEditorWindow));

            window.Show();
            window.Focus();
        }

        // Ctrl+S while the window has focus saves the file, not the scene. The editor element
        // also takes the key itself when the text has focus; the shortcut covers the case
        // where Unity's shortcut system sees the key first.
        [Shortcut("Hitbox Code/Run File", typeof(CodeEditorWindow), KeyCode.F5)]
        private static void RunShortcut(ShortcutArguments arguments)
        {
            if (arguments.context is CodeEditorWindow window) window._host?.Run();
        }

        [Shortcut("Hitbox Code/Save File", typeof(CodeEditorWindow), KeyCode.S, ShortcutModifiers.Action)]
        private static void SaveShortcut(ShortcutArguments arguments)
        {
            if (arguments.context is CodeEditorWindow window) window.SaveChanges();
        }

        private void GoToLine(int line)
        {
            if (line < 1) return;

            if (_host != null) _host.GoToLine(line);
            else _pendingLine = line;
        }

        private void CreateGUI()
        {
            _host = new CodeEditorHost();
            _host.StateChanged += OnHostStateChanged;

            _empty = new VisualElement();
            _empty.AddToClassList(EmptyClassName);
            _empty.style.flexGrow = 1f;
            _empty.style.alignItems = Align.Center;
            _empty.style.justifyContent = Justify.Center;

            var hint = new Label("Select a script in the Project window and choose \"Open in Code Editor\" in its Inspector,\nor select it and open this window from " + MenuPath.Replace("/", " > ") + ".");

            hint.style.unityTextAlign = TextAnchor.MiddleCenter;
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.style.opacity = 0.7f;

            _empty.Add(hint);

            rootVisualElement.Add(_host);
            rootVisualElement.Add(_empty);

            Load();
        }

        private void Load()
        {
            // Called before the interface exists when a window is opened from code.
            if (_host == null) return;

            AssetFileSource source = AssetFileSource.FromGuid(_guid);

            // The asset may have been deleted since the window last showed it.
            if (source == null) _guid = null;

            _host.Source = source;
            _host.style.display = source != null ? DisplayStyle.Flex : DisplayStyle.None;
            _empty.style.display = source != null ? DisplayStyle.None : DisplayStyle.Flex;

            if (_pendingLine > 0)
            {
                _host.GoToLine(_pendingLine);
                _pendingLine = -1;
            }

            RefreshTitle();
        }

        private void OnHostStateChanged(CodeEditorHost host)
        {
            RefreshTitle();
        }

        private void RefreshTitle()
        {
            var source = _host?.Source as AssetFileSource;

            if (source == null)
            {
                titleContent = new GUIContent(WindowTitle);
                hasUnsavedChanges = false;

                return;
            }

            titleContent = new GUIContent(source.DisplayName, AssetDatabase.GetCachedIcon(source.AssetPath), source.AssetPath);
            hasUnsavedChanges = _host.IsDirty;
            saveChangesMessage = source.DisplayName + " has unsaved changes. Save them?";
        }

        private void OnFocus()
        {
            // Coming back to the window is a good moment to notice a change made elsewhere.
            _host?.Buffer?.CheckSource();
        }

        private void OnProjectChange()
        {
            // The asset may have been renamed, moved or deleted.
            if (_host == null || string.IsNullOrEmpty(_guid)) return;

            if (string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(_guid))) Load();
            else RefreshTitle();
        }

        #endregion
    }
}
