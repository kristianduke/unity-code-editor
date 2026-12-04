using System;

namespace Hitbox.Code
{
    /// <summary>
    /// A run of characters in a document, as a start offset and a length.
    /// </summary>
    /// <remarks>
    /// Offsets count UTF-16 code units, the same unit <see cref="string"/> and UI Toolkit's caret
    /// use, so a span can be handed to either without conversion.
    /// </remarks>
    public readonly struct TextSpan : IEquatable<TextSpan>
    {
        #region Fields

        /// <summary>Offset of the first character.</summary>
        public readonly int Start;

        /// <summary>Number of characters covered. Zero for a caret position.</summary>
        public readonly int Length;

        #endregion

        #region Properties

        /// <summary>Offset just past the last character.</summary>
        public int End => Start + Length;

        /// <summary>True when the span covers no characters.</summary>
        public bool IsEmpty => Length == 0;

        #endregion

        #region Methods

        /// <summary>Builds a span from its two ends.</summary>
        public static TextSpan FromBounds(int start, int end)
        {
            return new TextSpan(start, end - start);
        }

        /// <summary>True when <paramref name="offset"/> is one of the covered characters.</summary>
        public bool Contains(int offset)
        {
            return offset >= Start && offset < End;
        }

        /// <summary>True when the two spans share a character or touch at an end.</summary>
        public bool IntersectsWith(TextSpan other)
        {
            return other.Start <= End && other.End >= Start;
        }

        public bool Equals(TextSpan other)
        {
            return Start == other.Start && Length == other.Length;
        }

        public override bool Equals(object obj)
        {
            return obj is TextSpan other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (Start * 397) ^ Length;
            }
        }

        public override string ToString()
        {
            return "[" + Start + ".." + End + ")";
        }

        public static bool operator ==(TextSpan left, TextSpan right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(TextSpan left, TextSpan right)
        {
            return !left.Equals(right);
        }

        #endregion

        #region Constructors

        public TextSpan(int start, int length)
        {
            if (start < 0) throw new ArgumentOutOfRangeException(nameof(start));
            if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));

            Start = start;
            Length = length;
        }

        #endregion
    }

    /// <summary>
    /// A position as a line and a column, both counted from zero.
    /// </summary>
    public readonly struct LinePosition : IEquatable<LinePosition>
    {
        #region Fields

        /// <summary>Zero-based line.</summary>
        public readonly int Line;

        /// <summary>Zero-based column, in UTF-16 code units from the start of the line.</summary>
        public readonly int Column;

        #endregion

        #region Methods

        public bool Equals(LinePosition other)
        {
            return Line == other.Line && Column == other.Column;
        }

        public override bool Equals(object obj)
        {
            return obj is LinePosition other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (Line * 397) ^ Column;
            }
        }

        public override string ToString()
        {
            return "(" + Line + "," + Column + ")";
        }

        #endregion

        #region Constructors

        public LinePosition(int line, int column)
        {
            Line = line;
            Column = column;
        }

        #endregion
    }

    /// <summary>
    /// One edit: the characters from <see cref="Start"/> for <see cref="OldLength"/> are replaced by
    /// <see cref="NewText"/>.
    /// </summary>
    /// <remarks>
    /// Insertions have an <see cref="OldLength"/> of zero and deletions an empty
    /// <see cref="NewText"/>. Everything that follows a document (token cache, diagnostics, a
    /// language's own incremental parser) is told about edits in this one shape.
    /// </remarks>
    public readonly struct TextChange
    {
        #region Fields

        /// <summary>Offset where the edit begins, in the text as it was before the edit.</summary>
        public readonly int Start;

        /// <summary>How many characters the edit removes.</summary>
        public readonly int OldLength;

        /// <summary>The characters the edit puts in their place. Never null.</summary>
        public readonly string NewText;

        #endregion

        #region Properties

        /// <summary>How many characters the edit inserts.</summary>
        public int NewLength => NewText.Length;

        /// <summary>How far everything after the edit moves. Negative when the text shrank.</summary>
        public int Delta => NewText.Length - OldLength;

        #endregion

        #region Methods

        public override string ToString()
        {
            return "@" + Start + " -" + OldLength + " +" + NewText.Length;
        }

        #endregion

        #region Constructors

        public TextChange(int start, int oldLength, string newText)
        {
            Start = start;
            OldLength = oldLength;
            NewText = newText ?? string.Empty;
        }

        #endregion
    }
}
