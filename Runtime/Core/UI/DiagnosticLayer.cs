using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code
{
    /// <summary>
    /// Draws the wavy underlines under whatever the diagnostics complain about.
    /// </summary>
    /// <remarks>
    /// The layer covers the editor's canvas and is never picked. It does no measuring of its
    /// own: the editor works out where each underline goes, because only it knows where the
    /// text field has put each character, and it can only ask that at a moment when the field's
    /// layout is up to date, which the moment of drawing is not.
    /// </remarks>
    internal sealed class DiagnosticLayer : VisualElement
    {
        #region Fields

        public const string UssClassName = "hb-code__diagnostics";

        private const float Amplitude = 1.25f;
        private const float HalfWave = 2.5f;
        private const float Drop = 2.25f;

        private readonly CodeTheme _theme;

        private List<Mark> _marks = new List<Mark>();
        private List<Mark> _previous = new List<Mark>();

        #endregion

        #region Properties

        /// <summary>How many underlines there are.</summary>
        public int MarkCount => _marks.Count;

        #endregion

        #region Methods

        public Mark GetMark(int index)
        {
            return _marks[index];
        }

        /// <summary>Starts a new set of underlines.</summary>
        public void Begin()
        {
            List<Mark> spare = _previous;

            _previous = _marks;
            _marks = spare;
            _marks.Clear();
        }

        public void Add(Mark mark)
        {
            _marks.Add(mark);
        }

        /// <summary>Finishes the set, and draws again if it differs from the last one.</summary>
        /// <returns>True when the set changed.</returns>
        public bool End()
        {
            bool same = _marks.Count == _previous.Count;

            for (var i = 0; same && i < _marks.Count; i++) same = _marks[i].Equals(_previous[i]);

            if (same) return false;

            MarkDirtyRepaint();
            return true;
        }

        /// <summary>The colours changed.</summary>
        public void Refresh()
        {
            if (_marks.Count > 0) MarkDirtyRepaint();
        }

        /// <summary>The first underline whose line and extent hold a point of the canvas, or -1.</summary>
        public int Find(Vector2 point, int from = 0)
        {
            for (int i = from; i < _marks.Count; i++)
            {
                Mark mark = _marks[i];

                if (point.y >= mark.Top && point.y < mark.Top + mark.Height && point.x >= mark.Left && point.x <= mark.Right) return i;
            }

            return -1;
        }

        private void OnGenerateVisualContent(MeshGenerationContext context)
        {
            if (_marks.Count == 0) return;

            Painter2D painter = context.painter2D;

            painter.lineWidth = 1f;
            painter.lineJoin = LineJoin.Miter;
            painter.lineCap = LineCap.Butt;

            for (var i = 0; i < _marks.Count; i++)
            {
                Mark mark = _marks[i];
                float y = mark.Top + mark.Height - Drop;
                float x = mark.Left;
                var up = false;

                painter.strokeColor = _theme.GetColor(mark.Severity);
                painter.BeginPath();
                painter.MoveTo(new Vector2(x, y - Amplitude));

                while (x < mark.Right)
                {
                    x = Math.Min(x + HalfWave, mark.Right);
                    painter.LineTo(new Vector2(x, up ? y - Amplitude : y + Amplitude));
                    up = !up;
                }

                painter.Stroke();
            }
        }

        #endregion

        #region Constructors

        public DiagnosticLayer(CodeTheme theme)
        {
            _theme = theme;

            pickingMode = PickingMode.Ignore;
            AddToClassList(UssClassName);

            generateVisualContent += OnGenerateVisualContent;
        }

        #endregion

        #region Types

        /// <summary>One underline: a stretch of one line of text.</summary>
        public readonly struct Mark : IEquatable<Mark>
        {
            public readonly float Left;
            public readonly float Right;
            public readonly float Top;
            public readonly float Height;
            public readonly DiagnosticSeverity Severity;

            /// <summary>Position of the diagnostic in the editor's list.</summary>
            public readonly int Diagnostic;

            public bool Equals(Mark other)
            {
                return Left.Equals(other.Left) && Right.Equals(other.Right) && Top.Equals(other.Top) && Height.Equals(other.Height) &&
                       Severity == other.Severity && Diagnostic == other.Diagnostic;
            }

            public override bool Equals(object obj)
            {
                return obj is Mark other && Equals(other);
            }

            public override int GetHashCode()
            {
                return Left.GetHashCode() ^ (Top.GetHashCode() * 397) ^ Diagnostic;
            }

            public Mark(float left, float right, float top, float height, DiagnosticSeverity severity, int diagnostic)
            {
                Left = left;
                Right = right;
                Top = top;
                Height = height;
                Severity = severity;
                Diagnostic = diagnostic;
            }
        }

        #endregion
    }
}
