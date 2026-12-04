using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    /// <summary>
    /// Draws the thin vertical lines that show how far each block of code is indented.
    /// </summary>
    /// <remarks>
    /// Like the <see cref="DiagnosticLayer"/>, it covers the editor's canvas, is never picked
    /// and measures nothing itself: the editor says where each line goes. It sits behind the
    /// text. Its colours are the USS custom properties <c>--hb-code-indent-guide</c> and
    /// <c>--hb-code-indent-guide-active</c>, which it inherits from the editor.
    /// </remarks>
    internal sealed class IndentGuideLayer : VisualElement
    {
        #region Fields

        public const string UssClassName = "hb-code__indent-guides";

        private const float Width = 1f;

        private static readonly CustomStyleProperty<Color> GuideProperty = new CustomStyleProperty<Color>("--hb-code-indent-guide");
        private static readonly CustomStyleProperty<Color> ActiveProperty = new CustomStyleProperty<Color>("--hb-code-indent-guide-active");

        private List<Guide> _guides = new List<Guide>();
        private List<Guide> _previous = new List<Guide>();

        private Color _color = new Color(1f, 1f, 1f, 0.1f);
        private Color _activeColor = new Color(1f, 1f, 1f, 0.28f);

        #endregion

        #region Properties

        /// <summary>How many lines there are.</summary>
        public int GuideCount => _guides.Count;

        #endregion

        #region Methods

        public Guide GetGuide(int index)
        {
            return _guides[index];
        }

        /// <summary>Starts a new set of lines.</summary>
        public void Begin()
        {
            List<Guide> spare = _previous;

            _previous = _guides;
            _guides = spare;
            _guides.Clear();
        }

        public void Add(Guide guide)
        {
            if (guide.Bottom > guide.Top) _guides.Add(guide);
        }

        /// <summary>Finishes the set, and draws again if it differs from the last one.</summary>
        public void End()
        {
            bool same = _guides.Count == _previous.Count;

            for (var i = 0; same && i < _guides.Count; i++) same = _guides[i].Equals(_previous[i]);

            if (!same) MarkDirtyRepaint();
        }

        private void OnCustomStyleResolved(CustomStyleResolvedEvent evt)
        {
            if (evt.customStyle.TryGetValue(GuideProperty, out Color color)) _color = color;
            if (evt.customStyle.TryGetValue(ActiveProperty, out Color active)) _activeColor = active;

            MarkDirtyRepaint();
        }

        private void OnGenerateVisualContent(MeshGenerationContext context)
        {
            if (_guides.Count == 0) return;

            // Plain rectangles rather than stroked paths: a hairline that is anti-aliased
            // smears across two pixels and looks fainter than it is.
            MeshWriteData mesh = context.Allocate(_guides.Count * 4, _guides.Count * 6);

            for (var i = 0; i < _guides.Count; i++)
            {
                Guide guide = _guides[i];
                Color32 color = guide.Active ? _activeColor : _color;
                float left = guide.X;
                float right = guide.X + Width;
                var first = (ushort)(i * 4);

                mesh.SetNextVertex(new Vertex { position = new Vector3(left, guide.Top, Vertex.nearZ), tint = color });
                mesh.SetNextVertex(new Vertex { position = new Vector3(right, guide.Top, Vertex.nearZ), tint = color });
                mesh.SetNextVertex(new Vertex { position = new Vector3(right, guide.Bottom, Vertex.nearZ), tint = color });
                mesh.SetNextVertex(new Vertex { position = new Vector3(left, guide.Bottom, Vertex.nearZ), tint = color });

                mesh.SetNextIndex(first);
                mesh.SetNextIndex((ushort)(first + 1));
                mesh.SetNextIndex((ushort)(first + 2));
                mesh.SetNextIndex(first);
                mesh.SetNextIndex((ushort)(first + 2));
                mesh.SetNextIndex((ushort)(first + 3));
            }
        }

        #endregion

        #region Constructors

        public IndentGuideLayer()
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList(UssClassName);

            generateVisualContent += OnGenerateVisualContent;
            RegisterCallback<CustomStyleResolvedEvent>(OnCustomStyleResolved);
        }

        #endregion

        #region Types

        /// <summary>One line: an indent column over a run of rows.</summary>
        public readonly struct Guide : IEquatable<Guide>
        {
            public readonly float X;
            public readonly float Top;
            public readonly float Bottom;

            /// <summary>True for the line of the block the caret is in.</summary>
            public readonly bool Active;

            public bool Equals(Guide other)
            {
                return X.Equals(other.X) && Top.Equals(other.Top) && Bottom.Equals(other.Bottom) && Active == other.Active;
            }

            public override bool Equals(object obj)
            {
                return obj is Guide other && Equals(other);
            }

            public override int GetHashCode()
            {
                return X.GetHashCode() ^ (Top.GetHashCode() * 397) ^ (Active ? 1 : 0);
            }

            public Guide(float x, float top, float bottom, bool active)
            {
                X = x;
                Top = top;
                Bottom = bottom;
                Active = active;
            }
        }

        #endregion
    }
}
