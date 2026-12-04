using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code.Editor
{
    /// <summary>
    /// Which colour set the code editor uses inside the Unity Editor.
    /// </summary>
    internal enum CodeEditorThemeChoice
    {
        /// <summary>Dark with Unity's dark skin, light with its light one.</summary>
        MatchEditor,

        Dark,

        Light
    }

    /// <summary>
    /// How the code editor looks and behaves inside the Unity Editor, for this user in this
    /// project.
    /// </summary>
    /// <remarks>
    /// Kept in the project's <c>UserSettings</c> folder, so one person's font size is not
    /// pushed onto the rest of the team through version control.
    /// </remarks>
    [FilePath("UserSettings/Hitbox.Code/Settings.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class CodeEditorSettings : ScriptableSingleton<CodeEditorSettings>
    {
        #region Fields

        public const int MinFontSize = 8;
        public const int MaxFontSize = 32;
        public const int MinInspectorHeight = 160;
        public const int MaxInspectorHeight = 2000;
        public const int MinConsoleHeight = 60;
        public const int MaxConsoleHeight = 1200;

        [SerializeField] private int _fontSize;
        [SerializeField] private CodeEditorThemeChoice _theme = CodeEditorThemeChoice.MatchEditor;
        [SerializeField] private CodeColorizerMode _colorizer = CodeColorizerMode.Auto;
        [SerializeField] private bool _showHeaderButton = true;
        [SerializeField] private int _inspectorHeight = 420;
        [SerializeField] private int _consoleHeight = 180;
        [SerializeField] private bool _showConsole;

        #endregion

        #region Events

        /// <summary>Raised after any setting has changed.</summary>
        public static event Action Changed;

        #endregion

        #region Properties

        /// <summary>Text size in pixels, or zero for the stylesheet's own size.</summary>
        public int FontSize
        {
            get => _fontSize;
            set => Set(ref _fontSize, value <= 0 ? 0 : Mathf.Clamp(value, MinFontSize, MaxFontSize));
        }

        public CodeEditorThemeChoice Theme
        {
            get => _theme;
            set => Set(ref _theme, value);
        }

        public CodeColorizerMode Colorizer
        {
            get => _colorizer;
            set => Set(ref _colorizer, value);
        }

        /// <summary>Whether asset Inspectors get an "Open in Code Editor" button in their header.</summary>
        public bool ShowHeaderButton
        {
            get => _showHeaderButton;
            set => Set(ref _showHeaderButton, value);
        }

        /// <summary>How tall the editor is when it sits inside an Inspector, in pixels.</summary>
        public int InspectorHeight
        {
            get => _inspectorHeight;
            set => Set(ref _inspectorHeight, Mathf.Clamp(value, MinInspectorHeight, MaxInspectorHeight));
        }

        /// <summary>How tall the console under an editor is, in pixels.</summary>
        public int ConsoleHeight
        {
            get => _consoleHeight;
            set => Set(ref _consoleHeight, Mathf.Clamp(value, MinConsoleHeight, MaxConsoleHeight));
        }

        /// <summary>Whether the console under an editor is open, for languages that have one.</summary>
        public bool ShowConsole
        {
            get => _showConsole;
            set => Set(ref _showConsole, value);
        }

        /// <summary>True when the light colour set should be used right now.</summary>
        public bool UseLightTheme => _theme == CodeEditorThemeChoice.Light || (_theme == CodeEditorThemeChoice.MatchEditor && !EditorGUIUtility.isProSkin);

        #endregion

        #region Methods

        /// <summary>Makes an editor element look the way the settings say.</summary>
        public void ApplyTo(CodeEditorElement editor)
        {
            editor.LightTheme = UseLightTheme;
            editor.FontSize = _fontSize;
            editor.ColorizerMode = _colorizer;
        }

        /// <summary>Makes a console look the way the settings say.</summary>
        public void ApplyTo(CodeConsoleElement console)
        {
            console.LightTheme = UseLightTheme;
            console.FontSize = _fontSize;
            console.Input.ColorizerMode = _colorizer;
        }

        private void Set<T>(ref T field, T value)
        {
            if (Equals(field, value)) return;

            field = value;

            Save(true);
            Changed?.Invoke();
        }

        #endregion
    }

    /// <summary>
    /// The code editor's page in Project Settings.
    /// </summary>
    public static class CodeEditorSettingsProvider
    {
        #region Fields

        /// <summary>Where the page is, for <see cref="SettingsService.OpenProjectSettings"/>.</summary>
        public const string SettingsPath = "Project/Hitbox Code";

        private static readonly List<Action<VisualElement>> Sections = new List<Action<VisualElement>>();

        #endregion

        #region Methods

        /// <summary>
        /// Adds a section to the bottom of the page, for a language or an add-on that has
        /// settings of its own. Call it from a method marked <c>[InitializeOnLoadMethod]</c>.
        /// </summary>
        /// <param name="build">Called with the page each time it is opened; add elements to it.</param>
        public static void AddSection(Action<VisualElement> build)
        {
            if (build != null && !Sections.Contains(build)) Sections.Add(build);
        }

        /// <summary>A heading for a section of the page.</summary>
        public static Label CreateHeading(string text)
        {
            var heading = new Label(text);

            heading.style.unityFontStyleAndWeight = FontStyle.Bold;
            heading.style.marginTop = 14f;
            heading.style.marginBottom = 4f;

            return heading;
        }

        [SettingsProvider]
        private static SettingsProvider Create()
        {
            return new SettingsProvider(SettingsPath, SettingsScope.Project)
            {
                label = "Hitbox Code",
                activateHandler = (_, root) => Build(root),
                keywords = new[] { "code", "editor", "font", "theme", "script", "inspector", "python", "syntax" }
            };
        }

        private static void Build(VisualElement root)
        {
            CodeEditorSettings settings = CodeEditorSettings.instance;

            var page = new ScrollView();

            page.style.paddingLeft = 10f;
            page.style.paddingRight = 6f;
            page.style.paddingTop = 4f;

            var title = new Label("Hitbox Code");

            title.style.fontSize = 19f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.marginBottom = 10f;

            page.Add(title);

            page.Add(new HelpBox("These settings are yours alone. They are kept in this project's UserSettings folder and are not shared through version control.", HelpBoxMessageType.Info));

            var theme = new EnumField("Colours", settings.Theme) { tooltip = "The colour set used by code editors in the Unity Editor." };

            theme.RegisterValueChangedCallback(evt => settings.Theme = (CodeEditorThemeChoice)evt.newValue);
            page.Add(theme);

            var fontSize = new IntegerField("Font size") { value = settings.FontSize, isDelayed = true, tooltip = "Text size in pixels. Zero uses the default size." };

            fontSize.RegisterValueChangedCallback(evt =>
            {
                settings.FontSize = evt.newValue;
                fontSize.SetValueWithoutNotify(settings.FontSize);
            });
            page.Add(fontSize);

            var colorizer = new EnumField("Colouring method", settings.Colorizer)
            {
                tooltip = "How syntax colours are drawn. Auto picks the fastest method this Unity version supports. Overlay works everywhere but lays the text out twice."
            };

            colorizer.RegisterValueChangedCallback(evt => settings.Colorizer = (CodeColorizerMode)evt.newValue);
            page.Add(colorizer);

            var inspectorHeight = new IntegerField("Height in Inspectors") { value = settings.InspectorHeight, isDelayed = true, tooltip = "How tall a code editor is when it is shown inside an Inspector, in pixels." };

            inspectorHeight.RegisterValueChangedCallback(evt =>
            {
                settings.InspectorHeight = evt.newValue;
                inspectorHeight.SetValueWithoutNotify(settings.InspectorHeight);
            });
            page.Add(inspectorHeight);

            var headerButton = new Toggle("Open button in Inspectors") { value = settings.ShowHeaderButton, tooltip = "Adds an \"Open in Code Editor\" button to the Inspector header of scripts and other files the code editor can open." };

            headerButton.RegisterValueChangedCallback(evt => settings.ShowHeaderButton = evt.newValue);
            page.Add(headerButton);

            foreach (Action<VisualElement> section in Sections) section(page);

            root.Add(page);
        }

        #endregion
    }
}
