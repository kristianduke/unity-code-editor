using System;
using System.Collections.Generic;

namespace Hitbox.Code
{
    /// <summary>
    /// One coloured piece of a line.
    /// </summary>
    public readonly struct Token : IEquatable<Token>
    {
        #region Fields

        /// <summary>Column of the first character, counted from the start of the line.</summary>
        public readonly int Start;

        /// <summary>Number of characters covered.</summary>
        public readonly int Length;

        public readonly TokenKind Kind;

        #endregion

        #region Properties

        /// <summary>Column just past the last character.</summary>
        public int End => Start + Length;

        #endregion

        #region Methods

        public bool Equals(Token other)
        {
            return Start == other.Start && Length == other.Length && Kind == other.Kind;
        }

        public override bool Equals(object obj)
        {
            return obj is Token other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (((Start * 397) ^ Length) * 397) ^ Kind.Id;
            }
        }

        public override string ToString()
        {
            return Kind.Name + "@" + Start + "+" + Length;
        }

        #endregion

        #region Constructors

        public Token(int start, int length, TokenKind kind)
        {
            Start = start;
            Length = length;
            Kind = kind;
        }

        #endregion
    }

    /// <summary>
    /// What a tokenizer has to remember from one line to the next, such as being inside a block
    /// comment or a multi-line string.
    /// </summary>
    /// <remarks>
    /// A single number is enough for the usual cases, and comparing two of them is how the editor
    /// knows when it can stop re-tokenizing after an edit. Pack whatever is needed into the 64 bits;
    /// only equality is ever asked of it from outside.
    /// </remarks>
    public readonly struct LineState : IEquatable<LineState>
    {
        #region Fields

        public readonly long Value;

        #endregion

        #region Methods

        public bool Equals(LineState other)
        {
            return Value == other.Value;
        }

        public override bool Equals(object obj)
        {
            return obj is LineState other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Value.GetHashCode();
        }

        public override string ToString()
        {
            return Value.ToString();
        }

        public static bool operator ==(LineState left, LineState right)
        {
            return left.Value == right.Value;
        }

        public static bool operator !=(LineState left, LineState right)
        {
            return left.Value != right.Value;
        }

        #endregion

        #region Constructors

        public LineState(long value)
        {
            Value = value;
        }

        #endregion
    }

    /// <summary>
    /// Splits source text into coloured tokens, one line at a time.
    /// </summary>
    /// <remarks>
    /// This is the one service a language must provide. It runs on the main thread on every
    /// keystroke, so it has to be quick and should not allocate: read the span, add to the list,
    /// return the state.
    /// <para>
    /// Working a line at a time is what makes highlighting incremental. After an edit the editor
    /// re-tokenizes from the changed line and stops at the first line whose end state comes out the
    /// same as before, so a keystroke usually costs one line however long the file is.
    /// </para>
    /// <para>
    /// An implementation must be stateless between calls and must give the same answer for the same
    /// line and starting state.
    /// </para>
    /// </remarks>
    public interface ILineTokenizer
    {
        /// <summary>The state before the first line of a document.</summary>
        LineState InitialState { get; }

        /// <summary>
        /// Tokenizes one line.
        /// </summary>
        /// <param name="line">The line's characters, without its line ending.</param>
        /// <param name="stateAtLineStart">The state returned for the line before.</param>
        /// <param name="tokens">
        /// List to add tokens to, in order and without overlaps. Characters left uncovered are drawn
        /// as <see cref="TokenKind.Text"/>, so whitespace needs no token. May be null when the
        /// caller only wants the state.
        /// </param>
        /// <returns>The state at the end of the line.</returns>
        LineState TokenizeLine(ReadOnlySpan<char> line, LineState stateAtLineStart, List<Token> tokens);
    }
}
