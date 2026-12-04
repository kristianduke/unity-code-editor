using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    /// <summary>How the editor puts token colours on screen.</summary>
    public enum CodeColorizerMode
    {
        /// <summary>The fastest way this version of Unity supports.</summary>
        Auto,

        /// <summary>
        /// Recolours the text field's own glyphs as they are meshed. One text mesh, no extra
        /// elements. Needs Unity 6000.5 or newer, the first to say which line each glyph is
        /// on; older versions use <see cref="Overlay"/> instead.
        /// </summary>
        VertexTint,

        /// <summary>
        /// Makes the field's text invisible and draws coloured text in a label laid over it.
        /// Works everywhere, at the price of laying the text out twice.
        /// </summary>
        Overlay,

        /// <summary>No colours: plain text.</summary>
        None
    }

    /// <summary>
    /// One way of getting token colours onto the text. The editor element owns exactly one.
    /// </summary>
    internal abstract class CodeColorizer
    {
        #region Properties

        protected CodeEditorElement Editor { get; private set; }

        #endregion

        #region Methods

        public void Attach(CodeEditorElement editor)
        {
            Editor = editor;
            OnAttach();
        }

        public void Detach()
        {
            OnDetach();
            Editor = null;
        }

        /// <summary>Called when the field's text, its tokens, its position or the theme changed.</summary>
        public abstract void Refresh();

        protected abstract void OnAttach();

        protected abstract void OnDetach();

        #endregion
    }

    /// <summary>The colourizer that does nothing.</summary>
    internal sealed class PlainColorizer : CodeColorizer
    {
        #region Methods

        public override void Refresh()
        {
        }

        protected override void OnAttach()
        {
        }

        protected override void OnDetach()
        {
        }

        #endregion
    }

#if UNITY_6000_5_OR_NEWER
    /// <summary>
    /// Colours code by rewriting the tint of each glyph's vertices as the text field meshes
    /// its text.
    /// </summary>
    /// <remarks>
    /// The field's text stays plain: no rich-text tags, so nothing the user types can be taken
    /// for markup, and the string in the field is the string in the document.
    /// <para>
    /// The two text generators hand over different information. The Advanced generator says
    /// which characters each glyph came from. The Standard generator does not, but it emits
    /// exactly one glyph per visible character, in order, and says which line each is on; that
    /// is enough to match glyphs to characters a line at a time. A line whose glyph count does
    /// not match its visible characters (an invisible character the font drops, say) is left
    /// in the plain colour rather than risk colouring it wrongly.
    /// </para>
    /// </remarks>
    internal sealed class VertexTintColorizer : CodeColorizer
    {
        #region Fields

        private readonly List<NativeSlice<Vertex>> _lineGlyphs = new List<NativeSlice<Vertex>>();

        #endregion

        #region Methods

        public override void Refresh()
        {
            Editor.TextElement.MarkDirtyRepaint();
        }

        protected override void OnAttach()
        {
            Editor.TextElement.PostProcessTextVertices = OnGlyphs;
            Editor.TextElement.MarkDirtyRepaint();
        }

        protected override void OnDetach()
        {
            Editor.TextElement.PostProcessTextVertices = null;
            Editor.TextElement.MarkDirtyRepaint();
        }

        private void OnGlyphs(TextElement.GlyphsEnumerable glyphs)
        {
            CodeEditorElement editor = Editor;

            if (editor == null || editor.Tokens == null) return;

#if UNITY_6000_6_OR_NEWER
            // Glyph.textRange, which says where in the text a glyph came from, is new in 6000.6.
            // Before it, the Advanced generator's glyphs are matched by line like the Standard's.
            if (editor.TextElement.resolvedStyle.unityTextGenerator == TextGeneratorType.Advanced)
            {
                TintByTextRange(editor, glyphs);
                return;
            }
#endif
            TintByLine(editor, glyphs);
        }

        private void TintByLine(CodeEditorElement editor, TextElement.GlyphsEnumerable glyphs)
        {
            int line = -1;

            _lineGlyphs.Clear();

            foreach (TextElement.Glyph glyph in glyphs)
            {
                if (glyph.line != line)
                {
                    TintLine(editor, line);
                    line = glyph.line;
                }

                _lineGlyphs.Add(glyph.vertices);
            }

            TintLine(editor, line);
        }

        private void TintLine(CodeEditorElement editor, int windowLine)
        {
            List<NativeSlice<Vertex>> glyphs = _lineGlyphs;

            if (glyphs.Count == 0) return;

            TextWindow window = editor.Window;

            if (windowLine < 0 || windowLine >= window.LineCount)
            {
                glyphs.Clear();
                return;
            }

            CodeDocument document = editor.Document;
            int docLine = window.GetLine(windowLine);
            TextSpan span = document.GetLineSpan(docLine);
            string text = document.GetText();
            var visible = 0;

            for (int i = span.Start; i < span.End; i++)
            {
                if (IsGlyphStart(text[i])) visible++;
            }

            if (GlyphsMatchLine(visible, glyphs.Count, windowLine == window.LineCount - 1))
            {
                IReadOnlyList<Token> tokens = editor.Tokens.GetTokens(docLine);
                CodeTheme theme = editor.Theme;
                int token = 0, glyph = 0;

                for (int i = span.Start; i < span.End; i++)
                {
                    if (!IsGlyphStart(text[i])) continue;

                    int column = i - span.Start;

                    while (token < tokens.Count && tokens[token].End <= column) token++;

                    if (token < tokens.Count && tokens[token].Start <= column && tokens[token].Kind != TokenKind.Text)
                    {
                        SetTint(glyphs[glyph], theme.GetColor(tokens[token].Kind));
                    }

                    glyph++;
                }
            }

            glyphs.Clear();
        }

#if UNITY_6000_6_OR_NEWER
        private static void TintByTextRange(CodeEditorElement editor, TextElement.GlyphsEnumerable glyphs)
        {
            TextWindow window = editor.Window;
            CodeDocument document = editor.Document;
            CodeTheme theme = editor.Theme;
            int length = window.Text.Length;
            int line = -1, token = 0;
            TextSpan span = default;
            IReadOnlyList<Token> tokens = null;

            foreach (TextElement.Glyph glyph in glyphs)
            {
                int index = glyph.textRange.start;

                if (index < 0 || index >= length) continue;

                int offset = window.CharacterOffset(index);

                // Glyphs nearly always arrive in text order, so the line rarely has to be looked up.
                if (tokens == null || offset < span.Start || offset > span.End)
                {
                    line = document.GetPosition(offset).Line;
                    span = document.GetLineSpan(line);
                    tokens = editor.Tokens.GetTokens(line);
                    token = 0;
                }

                int column = offset - span.Start;

                if (token < tokens.Count && tokens[token].Start > column) token = 0;

                while (token < tokens.Count && tokens[token].End <= column) token++;

                if (token < tokens.Count && tokens[token].Start <= column && tokens[token].Kind != TokenKind.Text)
                {
                    SetTint(glyph.vertices, theme.GetColor(tokens[token].Kind));
                }
            }
        }
#endif

        /// <summary>
        /// Whether a line's glyphs can be matched to its visible characters one for one.
        /// </summary>
        /// <remarks>
        /// An editable text field renders its text with one invisible character added at the end,
        /// for the caret to stand after, and the Standard generator makes a glyph for it. So the
        /// field's last line has one glyph more than it has visible characters; it comes after
        /// all of them, so the rest still match in order.
        /// </remarks>
        internal static bool GlyphsMatchLine(int visibleCharacters, int glyphs, bool lastLine)
        {
            return glyphs == visibleCharacters || (lastLine && glyphs == visibleCharacters + 1);
        }

        // The Standard generator makes no glyph for white space, and one for a surrogate pair.
        private static bool IsGlyphStart(char c)
        {
            return !char.IsWhiteSpace(c) && !char.IsLowSurrogate(c);
        }

        private static void SetTint(NativeSlice<Vertex> vertices, Color32 colour)
        {
            for (var i = 0; i < vertices.Length; i++)
            {
                Vertex vertex = vertices[i];

                vertex.tint = colour;
                vertices[i] = vertex;
            }
        }

        #endregion
    }
#endif

    /// <summary>
    /// Colours code by drawing it a second time, as rich text, in a label that sits exactly
    /// over a text field whose own text is made invisible.
    /// </summary>
    /// <remarks>
    /// This is the only way to colour editable text before Unity 6000.5, and a fallback after
    /// it. The field still does all the editing; only its glyphs are hidden. The caret and the
    /// selection stay visible because they are drawn in their own colours, and the label lies
    /// over them so that selected text is not dimmed by the selection's colour.
    /// <para>
    /// The label has rich text switched on, so the user's text has to be kept from reading as
    /// markup. A zero-width space is slipped in after every <c>&lt;</c>, which breaks any tag
    /// without moving a single glyph.
    /// </para>
    /// </remarks>
    internal sealed class OverlayColorizer : CodeColorizer
    {
        #region Fields

        public const string OverlayClassName = "hb-code--overlay";
        public const string LayerClassName = "hb-code__color-layer";

        private const char ZeroWidthSpace = '​';

        private readonly StringBuilder _builder = new StringBuilder();
        private readonly List<string> _openTags = new List<string>();

        private Label _label;
        private int _themeVersion = -1;

        #endregion

        #region Methods

        public override void Refresh()
        {
            CodeEditorElement editor = Editor;

            _label.style.top = editor.Field.style.top;
            _label.style.fontSize = editor.FontSizeStyle;
            _label.text = Build(editor);
        }

        protected override void OnAttach()
        {
            _label = new Label
            {
                pickingMode = PickingMode.Ignore,
                enableRichText = true,
                parseEscapeSequences = false
            };

            _label.AddToClassList(CodeEditorElement.TextClassName);
            _label.AddToClassList(LayerClassName);

            // Over the field, and ignored by the pointer, so the field still gets every click.
            Editor.Canvas.Insert(Editor.Canvas.IndexOf(Editor.Field) + 1, _label);
            Editor.AddToClassList(OverlayClassName);

            Refresh();
        }

        protected override void OnDetach()
        {
            Editor.RemoveFromClassList(OverlayClassName);
            _label.RemoveFromHierarchy();
            _label = null;
        }

        private string Build(CodeEditorElement editor)
        {
            TextWindow window = editor.Window;
            CodeDocument document = editor.Document;
            LineTokenStore store = editor.Tokens;
            CodeTheme theme = editor.Theme;
            string text = document.GetText();
            StringBuilder builder = _builder;

            if (_themeVersion != theme.Version)
            {
                _themeVersion = theme.Version;
                _openTags.Clear();
            }

            builder.Clear();

            for (var row = 0; row < window.LineCount; row++)
            {
                if (row > 0) builder.Append('\n');

                int line = window.GetLine(row);
                TextSpan span = document.GetLineSpan(line);
                var column = 0;

                if (store != null)
                {
                    IReadOnlyList<Token> tokens = store.GetTokens(line);

                    for (var i = 0; i < tokens.Count; i++)
                    {
                        Token token = tokens[i];

                        if (token.Start < column || token.End > span.Length) continue;

                        AppendEscaped(builder, text, span.Start + column, token.Start - column);

                        if (token.Kind == TokenKind.Text)
                        {
                            AppendEscaped(builder, text, span.Start + token.Start, token.Length);
                        }
                        else
                        {
                            builder.Append(GetOpenTag(theme, token.Kind));
                            AppendEscaped(builder, text, span.Start + token.Start, token.Length);
                            builder.Append("</color>");
                        }

                        column = token.End;
                    }
                }

                AppendEscaped(builder, text, span.Start + column, span.Length - column);
            }

            return builder.ToString();
        }

        private string GetOpenTag(CodeTheme theme, TokenKind kind)
        {
            while (_openTags.Count <= kind.Id) _openTags.Add(null);

            return _openTags[kind.Id] ??= "<color=#" + ColorUtility.ToHtmlStringRGBA(theme.GetColor(kind)) + ">";
        }

        private static void AppendEscaped(StringBuilder builder, string text, int start, int length)
        {
            int end = start + length;

            for (int i = start; i < end; i++)
            {
                char c = text[i];

                builder.Append(c);

                if (c == '<') builder.Append(ZeroWidthSpace);
            }
        }

        #endregion
    }
}
