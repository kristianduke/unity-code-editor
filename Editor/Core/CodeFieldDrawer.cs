using System;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code.Editor
{
    /// <summary>
    /// Draws a string field marked with <see cref="CodeFieldAttribute"/> as a code editor.
    /// </summary>
    /// <remarks>
    /// The field's value is the text; there is no file and nothing to save. Edits are written
    /// to the property a moment after the typing stops and at once when the editor loses
    /// focus, each write being one step for Unity's Undo. A change that comes from outside
    /// (Undo, a prefab revert, a script) replaces the text in the editor.
    /// </remarks>
    [CustomPropertyDrawer(typeof(CodeFieldAttribute))]
    internal sealed class CodeFieldDrawer : PropertyDrawer
    {
        #region Fields

        private const float ImguiLineHeight = 15f;

        #endregion

        #region Methods

        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            if (property.propertyType != SerializedPropertyType.String) return new PropertyField(property);

            return new CodeFieldElement(property, (CodeFieldAttribute)attribute);
        }

        // Inspectors still drawn with IMGUI get a plain text area: the right value, editable,
        // without the colours.
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (property.propertyType != SerializedPropertyType.String)
            {
                EditorGUI.PropertyField(position, property, label, true);
                return;
            }

            EditorGUI.BeginProperty(position, label, property);

            var labelRect = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            var textRect = new Rect(position.x, labelRect.yMax + 2f, position.width, position.height - labelRect.height - 2f);

            EditorGUI.LabelField(labelRect, label);
            EditorGUI.BeginChangeCheck();

            string text = EditorGUI.TextArea(textRect, property.stringValue);

            if (EditorGUI.EndChangeCheck()) property.stringValue = text;

            EditorGUI.EndProperty();
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (property.propertyType != SerializedPropertyType.String) return EditorGUI.GetPropertyHeight(property, label, true);

            var field = (CodeFieldAttribute)attribute;
            int lines = Mathf.Clamp(CountLines(property.stringValue), Math.Max(1, field.MinLines), Math.Max(field.MinLines, field.MaxLines));

            return EditorGUIUtility.singleLineHeight + 2f + lines * ImguiLineHeight + 6f;
        }

        internal static int CountLines(string text)
        {
            var lines = 1;

            if (text == null) return lines;

            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') lines++;
            }

            return lines;
        }

        #endregion
    }

    /// <summary>
    /// The element behind <see cref="CodeFieldDrawer"/>: a label and a code editor bound to
    /// one string property.
    /// </summary>
    internal sealed class CodeFieldElement : VisualElement
    {
        #region Fields

        public const string UssClassName = "hb-code-field";

        private const long WriteDelayMs = 300;

        private readonly SerializedProperty _property;
        private readonly Label _label;
        private readonly CodeEditorElement _editor;
        private readonly IVisualElementScheduledItem _writer;

        private bool _writePending;
        private bool _readingProperty;

        #endregion

        #region Properties

        internal CodeEditorElement Editor => _editor;

        #endregion

        #region Methods

        private void OnAttachToPanel(AttachToPanelEvent evt)
        {
            CodeEditorSettings.Changed += ApplySettings;

            ApplySettings();
        }

        private void OnDetachFromPanel(DetachFromPanelEvent evt)
        {
            CodeEditorSettings.Changed -= ApplySettings;

            Write();
        }

        private void ApplySettings()
        {
            CodeEditorSettings.instance.ApplyTo(_editor);
        }

        private void OnDocumentChanged(CodeDocument document, TextChange change)
        {
            if (_readingProperty) return;

            _writePending = true;
            _writer.ExecuteLater(WriteDelayMs);
        }

        private void Write()
        {
            if (!_writePending) return;

            _writePending = false;
            _writer.Pause();

            // The Inspector may have been rebuilt, or its objects destroyed, since the edit.
            if (!IsPropertyAlive()) return;

            _property.serializedObject.Update();
            _property.stringValue = _editor.Text;
            _property.serializedObject.ApplyModifiedProperties();
        }

        private void Read(SerializedProperty property)
        {
            if (_writePending) return;

            _editor.IsReadOnly = property.hasMultipleDifferentValues || !property.editable;
            _label.tooltip = property.hasMultipleDifferentValues ? "The selected objects have different values, so the text cannot be edited here." : property.tooltip;

            string value = property.hasMultipleDifferentValues ? string.Empty : CodeDocument.NormalizeLineEndings(property.stringValue ?? string.Empty);

            if (string.Equals(value, _editor.Text, StringComparison.Ordinal)) return;

            _readingProperty = true;

            try
            {
                _editor.Text = value;
            }
            finally
            {
                _readingProperty = false;
            }
        }

        private bool IsPropertyAlive()
        {
            try
            {
                return _property.serializedObject != null && _property.serializedObject.targetObject != null;
            }
            catch (Exception exception) when (exception is NullReferenceException || exception is ArgumentNullException || exception is ObjectDisposedException)
            {
                return false;
            }
        }

        #endregion

        #region Constructors

        public CodeFieldElement(SerializedProperty property, CodeFieldAttribute field)
        {
            _property = property;

            AddToClassList(UssClassName);

            style.marginTop = 2f;
            style.marginBottom = 4f;

            _label = new Label(property.displayName);
            _label.style.marginLeft = 3f;
            _label.style.marginBottom = 2f;

            _editor = new CodeEditorElement
            {
                LanguageId = field.LanguageId,
                ShowLineNumbers = false,
                ShowDiagnostics = field.ShowDiagnostics
            };

            // As tall as the text, within the limits the attribute sets.
            _editor.FitHeightToLines(field.MinLines, Math.Max(field.MinLines, field.MaxLines));
            _editor.style.marginLeft = 3f;

            Add(_label);
            Add(_editor);

            _writer = schedule.Execute(Write);
            _writer.Pause();

            Read(property);

            _editor.Document.Changed += OnDocumentChanged;
            _editor.RegisterCallback<FocusOutEvent>(_ => Write());

            this.TrackPropertyValue(property, Read);

            RegisterCallback<AttachToPanelEvent>(OnAttachToPanel);
            RegisterCallback<DetachFromPanelEvent>(OnDetachFromPanel);
        }

        #endregion
    }
}
