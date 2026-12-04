using System.Collections.Generic;
using UnityEngine;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    /// <summary>
    /// The colours the editor paints with, as read from the stylesheet.
    /// </summary>
    /// <remarks>
    /// Token colours cannot be applied by USS selectors, because tokens are not elements: they
    /// are runs of glyphs inside one text element. The stylesheet therefore declares them as
    /// custom properties, and this class reads them into a table the colourizer can index by
    /// token kind while it walks the glyphs.
    /// </remarks>
    public sealed class CodeTheme
    {
        #region Fields

        private const string TokenPrefix = "--hb-code-token-";

        private const string FontPropertyName = "--hb-code-font";

        private static readonly CustomStyleProperty<Color> TextProperty = new CustomStyleProperty<Color>("--hb-code-text");

        // Indexed by DiagnosticSeverity.
        private static readonly CustomStyleProperty<Color>[] SeverityProperties =
        {
            new CustomStyleProperty<Color>("--hb-code-hint"),
            new CustomStyleProperty<Color>("--hb-code-info"),
            new CustomStyleProperty<Color>("--hb-code-warning"),
            new CustomStyleProperty<Color>("--hb-code-error")
        };

        private readonly Color32[] _severities =
        {
            new Color32(160, 160, 160, 255), new Color32(55, 148, 255, 255), new Color32(204, 167, 0, 255), new Color32(244, 71, 71, 255)
        };
        private static readonly CustomStyleProperty<Font> FontProperty = new CustomStyleProperty<Font>(FontPropertyName);
        private static readonly CustomStyleProperty<FontAsset> FontAssetProperty = new CustomStyleProperty<FontAsset>(FontPropertyName);

        private readonly Dictionary<ushort, Color32> _declared = new Dictionary<ushort, Color32>();
        private readonly List<Color32> _resolved = new List<Color32>();

        #endregion

        #region Properties

        /// <summary>Colour of text that is not part of any coloured token.</summary>
        public Color32 Text { get; private set; } = new Color32(212, 212, 212, 255);

        /// <summary>
        /// The font file named by <c>--hb-code-font</c>, or null. The editor builds its own
        /// font asset from it, which is what lets it set the width of a tab.
        /// </summary>
        public Font Font { get; private set; }

        /// <summary>
        /// The font asset named by <c>--hb-code-font</c>, when the stylesheet points at one
        /// instead of at a font file. It is used as it is, tab width included.
        /// </summary>
        public FontAsset FontAsset { get; private set; }

        /// <summary>Goes up each time the colours are read again, so users of the table can
        /// tell when what they cached is out of date.</summary>
        public int Version { get; private set; }

        #endregion

        #region Methods

        /// <summary>
        /// The colour for a token kind. A kind the stylesheet does not mention takes the colour
        /// of the kind it falls back to, and in the end the plain text colour.
        /// </summary>
        public Color32 GetColor(TokenKind kind)
        {
            // Kinds can be registered after the stylesheet was read, so the table grows on demand.
            while (_resolved.Count <= kind.Id)
            {
                _resolved.Add(Resolve((ushort)_resolved.Count));
            }

            return _resolved[kind.Id];
        }

        /// <summary>The colour of the underline for a diagnostic of the given severity.</summary>
        public Color32 GetColor(DiagnosticSeverity severity)
        {
            return _severities[Mathf.Clamp((int)severity, 0, _severities.Length - 1)];
        }

        internal void Read(ICustomStyle style)
        {
            if (style.TryGetValue(TextProperty, out Color text)) Text = text;

            for (var i = 0; i < SeverityProperties.Length; i++)
            {
                if (style.TryGetValue(SeverityProperties[i], out Color severity)) _severities[i] = severity;
            }

            // One property, two kinds of asset it may point at.
            Font = style.TryGetValue(FontProperty, out Font font) ? font : null;
            FontAsset = Font == null && style.TryGetValue(FontAssetProperty, out FontAsset fontAsset) ? fontAsset : null;

            _declared.Clear();
            _resolved.Clear();

            int count = TokenKind.Count;

            for (ushort id = 0; id < count; id++)
            {
                var property = new CustomStyleProperty<Color>(TokenPrefix + new TokenKind(id).Name.ToLowerInvariant());

                if (style.TryGetValue(property, out Color colour)) _declared[id] = colour;
            }

            Version++;
        }

        private Color32 Resolve(ushort id)
        {
            // Fallbacks always end at a built-in kind, which is its own fallback.
            for (var guard = 0; guard < 8; guard++)
            {
                if (_declared.TryGetValue(id, out Color32 colour)) return colour;

                ushort fallback = new TokenKind(id).Fallback.Id;

                if (fallback == id) break;

                id = fallback;
            }

            return Text;
        }

        #endregion
    }
}
