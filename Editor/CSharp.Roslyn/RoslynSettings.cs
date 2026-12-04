using System;
using Hitbox.Code.Editor;
using Hitbox.Code.Roslyn;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code.CSharp.Roslyn.Editor
{
    /// <summary>
    /// Whether C# is checked by the compiler while typing, and how much of the project it
    /// sees. Per user, like the editor's other settings.
    /// </summary>
    [FilePath("UserSettings/Hitbox.Code/CSharp.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class RoslynSettings : ScriptableSingleton<RoslynSettings>
    {
        #region Fields

        [SerializeField] private bool _enabled = true;
        [SerializeField] private bool _wholeProject;

        #endregion

        #region Events

        public static event Action Changed;

        #endregion

        #region Properties

        /// <summary>Whether scripts are checked by the compiler as they are typed.</summary>
        public bool Enabled
        {
            get => _enabled;
            set => Set(ref _enabled, value);
        }

        /// <summary>
        /// Whether the check knows the whole project: every compile error as it is typed, and
        /// members after a dot. Off, it knows only the script's own syntax.
        /// </summary>
        public bool WholeProject
        {
            get => _wholeProject;
            set => Set(ref _wholeProject, value);
        }

        #endregion

        #region Methods

        private void Set(ref bool field, bool value)
        {
            if (field == value) return;

            field = value;

            Save(true);
            Changed?.Invoke();
        }

        [InitializeOnLoadMethod]
        private static void AddSettingsSection()
        {
            CodeEditorSettingsProvider.AddSection(Build);
        }

        private static void Build(VisualElement page)
        {
            RoslynSettings settings = instance;

            page.Add(CodeEditorSettingsProvider.CreateHeading("C#"));

            var enabled = new Toggle("Check scripts as you type") { value = settings.Enabled };
            var wholeProject = new Toggle("Know the whole project") { value = settings.WholeProject };

            enabled.tooltip = "Mistakes in a script's syntax are underlined as you type, with the compiler's own messages.";
            wholeProject.tooltip = "Every compile error is underlined as you type, and the members of a type are offered after a dot. " +
                "Each open script reads its whole assembly, which takes memory and a few seconds when the script is opened.";

            wholeProject.SetEnabled(settings.Enabled);

            enabled.RegisterValueChangedCallback(change =>
            {
                settings.Enabled = change.newValue;
                wholeProject.SetEnabled(change.newValue);
            });

            wholeProject.RegisterValueChangedCallback(change => settings.WholeProject = change.newValue);

            var note = new Label("Uses the .NET Compiler Platform " + RoslynInfo.RoslynVersion + ". Compiler warnings appear after a save, as in the Console.");

            note.style.whiteSpace = WhiteSpace.Normal;
            note.style.marginTop = 4f;
            note.style.opacity = 0.7f;

            page.Add(enabled);
            page.Add(wholeProject);
            page.Add(note);
        }

        #endregion
    }
}
