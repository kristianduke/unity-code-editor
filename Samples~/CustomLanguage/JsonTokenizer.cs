using System;
using System.Collections.Generic;

namespace Hitbox.Code.Samples
{
    /// <summary>
    /// Colours JSON: strings, numbers, the three literal words and the punctuation.
    /// </summary>
    /// <remarks>
    /// A tokenizer is the one thing a language has to supply. It is given one line and the
    /// state the line before ended in, and adds a token for each coloured piece. Nothing in
    /// JSON runs over a line ending, so the state here never changes; a language with block
    /// comments or multi-line strings would return a different state while inside one.
    /// </remarks>
    public sealed class JsonTokenizer : ILineTokenizer
    {
        #region Fields

        /// <summary>The one instance. A tokenizer keeps nothing between calls, so one is enough.</summary>
        public static readonly JsonTokenizer Instance = new JsonTokenizer();

        /// <summary>
        /// A kind of token of this language's own: the name of a property. A theme colours it
        /// with <c>--hb-code-token-jsonkey</c>; one that does not know it uses the colour of the
        /// kind given as the fallback.
        /// </summary>
        public static readonly TokenKind Key = TokenKind.Register("JsonKey", TokenKind.Identifier);

        #endregion

        #region Properties

        public LineState InitialState => default;

        #endregion

        #region Methods

        public LineState TokenizeLine(ReadOnlySpan<char> line, LineState stateAtLineStart, List<Token> tokens)
        {
            // Only the state was asked for, and it is always the same.
            if (tokens == null) return default;

            var at = 0;

            while (at < line.Length)
            {
                char character = line[at];

                if (character == ' ' || character == '\t')
                {
                    at++;
                }
                else if (character == '"')
                {
                    at = ReadString(line, at, tokens);
                }
                else if (character == '-' || IsDigit(character))
                {
                    at = ReadNumber(line, at, tokens);
                }
                else if (IsLetter(character))
                {
                    at = ReadWord(line, at, tokens);
                }
                else if (character == '{' || character == '}' || character == '[' || character == ']' || character == ',' || character == ':')
                {
                    tokens.Add(new Token(at, 1, TokenKind.Punctuation));
                    at++;
                }
                else
                {
                    // Anything else has no place in JSON. An Error token is underlined by the
                    // built-in checks without any more work here.
                    tokens.Add(new Token(at, 1, TokenKind.Error));
                    at++;
                }
            }

            return default;
        }

        private static int ReadString(ReadOnlySpan<char> line, int start, List<Token> tokens)
        {
            int at = start + 1;
            var closed = false;

            while (at < line.Length)
            {
                char character = line[at++];

                if (character == '\\')
                {
                    at = Math.Min(at + 1, line.Length);
                }
                else if (character == '"')
                {
                    closed = true;
                    break;
                }
            }

            if (!closed)
            {
                // The built-in checks report this kind as a string that was never closed.
                tokens.Add(new Token(start, at - start, TokenKind.UnterminatedString));

                return at;
            }

            // A string followed by a colon is the name of a property.
            int next = at;

            while (next < line.Length && (line[next] == ' ' || line[next] == '\t')) next++;

            bool isKey = next < line.Length && line[next] == ':';

            tokens.Add(new Token(start, at - start, isKey ? Key : TokenKind.String));

            return at;
        }

        private static int ReadNumber(ReadOnlySpan<char> line, int start, List<Token> tokens)
        {
            int at = start + 1;

            while (at < line.Length)
            {
                char character = line[at];
                bool sign = (character == '+' || character == '-') && (line[at - 1] == 'e' || line[at - 1] == 'E');

                if (!IsDigit(character) && character != '.' && character != 'e' && character != 'E' && !sign) break;

                at++;
            }

            // A minus sign with nothing after it is not a number.
            bool valid = at - start > 1 || IsDigit(line[start]);

            tokens.Add(new Token(start, at - start, valid ? TokenKind.Number : TokenKind.Error));

            return at;
        }

        private static int ReadWord(ReadOnlySpan<char> line, int start, List<Token> tokens)
        {
            int at = start;

            while (at < line.Length && IsLetter(line[at])) at++;

            ReadOnlySpan<char> word = line.Slice(start, at - start);

            bool known = word.SequenceEqual("true".AsSpan()) || word.SequenceEqual("false".AsSpan()) || word.SequenceEqual("null".AsSpan());

            tokens.Add(new Token(start, at - start, known ? TokenKind.Keyword : TokenKind.Error));

            return at;
        }

        private static bool IsDigit(char character)
        {
            return character >= '0' && character <= '9';
        }

        private static bool IsLetter(char character)
        {
            return (character >= 'a' && character <= 'z') || (character >= 'A' && character <= 'Z');
        }

        #endregion
    }
}
