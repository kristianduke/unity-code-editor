using System;

namespace Hitbox.Code
{
    /// <summary>
    /// A selection in document offsets: where it was started and where the caret is now.
    /// </summary>
    /// <remarks>
    /// The two ends are kept apart rather than sorted because extending a selection moves the
    /// caret and leaves the anchor alone, whichever of them comes first in the text.
    /// </remarks>
    public readonly struct CodeSelection : IEquatable<CodeSelection>
    {
        #region Fields

        /// <summary>The end that stays put while the selection is extended.</summary>
        public readonly int Anchor;

        /// <summary>The end the caret is drawn at.</summary>
        public readonly int Caret;

        #endregion

        #region Properties

        /// <summary>The earlier of the two ends.</summary>
        public int Start => Math.Min(Anchor, Caret);

        /// <summary>The later of the two ends.</summary>
        public int End => Math.Max(Anchor, Caret);

        /// <summary>Number of characters selected.</summary>
        public int Length => Math.Abs(Caret - Anchor);

        /// <summary>True when nothing is selected and there is only a caret.</summary>
        public bool IsEmpty => Anchor == Caret;

        /// <summary>The selected range, in text order.</summary>
        public TextSpan Span => new TextSpan(Start, Length);

        #endregion

        #region Methods

        /// <summary>A caret at <paramref name="offset"/> with nothing selected.</summary>
        public static CodeSelection At(int offset)
        {
            return new CodeSelection(offset, offset);
        }

        /// <summary>The same anchor with the caret moved to <paramref name="caret"/>.</summary>
        public CodeSelection WithCaret(int caret)
        {
            return new CodeSelection(Anchor, caret);
        }

        public bool Equals(CodeSelection other)
        {
            return Anchor == other.Anchor && Caret == other.Caret;
        }

        public override bool Equals(object obj)
        {
            return obj is CodeSelection other && Equals(other);
        }

        public override int GetHashCode()
        {
            return unchecked((Anchor * 397) ^ Caret);
        }

        public override string ToString()
        {
            return IsEmpty ? $"[{Caret}]" : $"[{Anchor}->{Caret}]";
        }

        public static bool operator ==(CodeSelection left, CodeSelection right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(CodeSelection left, CodeSelection right)
        {
            return !left.Equals(right);
        }

        #endregion

        #region Constructors

        public CodeSelection(int anchor, int caret)
        {
            Anchor = anchor;
            Caret = caret;
        }

        #endregion
    }
}
