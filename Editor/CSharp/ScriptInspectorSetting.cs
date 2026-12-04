using System;
using System.Collections.Generic;
using Hitbox.Code.Editor;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine.UIElements;

namespace Hitbox.Code.CSharp.Editor
{
    /// <summary>
    /// Switches the in-Inspector script editor on and off.
    /// </summary>
    /// <remarks>
    /// Unity lets a package replace the Inspector of a type, but offers no supported way to
    /// hand a replaced Inspector back to the built-in one at run time. So the replacement
    /// lives in an assembly of its own that only compiles when a scripting define symbol is
    /// present, and this switch adds or removes the symbol. With the symbol gone the
    /// replacement does not exist, and Unity's own Inspector is simply what is left.
    /// <para>
    /// The symbol is a Player setting, stored in <c>ProjectSettings</c> and so shared with
    /// everyone on the project, and it is set per platform. The settings page says both.
    /// </para>
    /// </remarks>
    public static class ScriptInspectorSetting
    {
        #region Fields

        /// <summary>The scripting define symbol that turns the in-Inspector script editor on.</summary>
        public const string DefineSymbol = "HITBOX_CODE_SCRIPT_INSPECTOR";

        #endregion

        #region Properties

        /// <summary>True when the symbol is set for the platform the Editor is building for.</summary>
        public static bool IsEnabled
        {
            get
            {
                PlayerSettings.GetScriptingDefineSymbols(CurrentTarget, out string[] symbols);

                return Array.IndexOf(symbols, DefineSymbol) >= 0;
            }
        }

        private static NamedBuildTarget CurrentTarget
        {
            get
            {
                BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
                BuildTargetGroup group = BuildPipeline.GetBuildTargetGroup(target);

                bool server = group == BuildTargetGroup.Standalone && EditorUserBuildSettings.standaloneBuildSubtarget == StandaloneBuildSubtarget.Server;

                return server ? NamedBuildTarget.Server : NamedBuildTarget.FromBuildTargetGroup(group);
            }
        }

        #endregion

        #region Methods

        /// <summary>
        /// Adds or removes the symbol for the current platform. Unity recompiles scripts in
        /// answer, and the Inspector changes when that is done.
        /// </summary>
        public static void SetEnabled(bool enabled)
        {
            NamedBuildTarget target = CurrentTarget;

            PlayerSettings.GetScriptingDefineSymbols(target, out string[] current);

            var symbols = new List<string>(current);
            bool present = symbols.Contains(DefineSymbol);

            if (present == enabled) return;

            if (enabled) symbols.Add(DefineSymbol);
            else symbols.RemoveAll(symbol => symbol == DefineSymbol);

            PlayerSettings.SetScriptingDefineSymbols(target, symbols.ToArray());
        }

        [InitializeOnLoadMethod]
        private static void AddSettingsSection()
        {
            CodeEditorSettingsProvider.AddSection(BuildSection);
        }

        private static void BuildSection(VisualElement page)
        {
            page.Add(CodeEditorSettingsProvider.CreateHeading("C# scripts"));

            var toggle = new Toggle("Edit scripts in the Inspector")
            {
                value = IsEnabled,
                tooltip = "Shows an editor in place of the read-only text Unity displays when a script is selected."
            };

            toggle.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue == IsEnabled) return;

                string question = evt.newValue
                    ? "This adds the scripting define symbol " + DefineSymbol + " to the Player settings of the current platform and recompiles your scripts.\n\nPlayer settings are part of the project, so the change reaches everyone who shares it."
                    : "This removes the scripting define symbol " + DefineSymbol + " from the Player settings of the current platform and recompiles your scripts. Unity's own script Inspector comes back.";

                if (!EditorUtility.DisplayDialog("Hitbox Code", question, evt.newValue ? "Turn On" : "Turn Off", "Cancel"))
                {
                    toggle.SetValueWithoutNotify(IsEnabled);
                    return;
                }

                SetEnabled(evt.newValue);
            });

            page.Add(toggle);
            page.Add(new HelpBox(
                "Off by default, so Unity's script Inspector is left alone. Turning it on sets the scripting define symbol " + DefineSymbol +
                " for the current platform; unlike the settings above, that is stored in ProjectSettings and shared with your team. Scripts can always be edited in the Code Editor window without it.",
                HelpBoxMessageType.Info));
        }

        #endregion
    }
}
