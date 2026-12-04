using System;
using System.Collections.Generic;

namespace Hitbox.Code.CSharp
{
    /// <summary>
    /// Colours C# source, a line at a time.
    /// </summary>
    /// <remarks>
    /// This is the highlighter that is always there: it needs no compiler, so it works in a player
    /// and gives instant colour in the Editor before any slower, more exact classifier has had its
    /// say. It is a lexer, not a parser. It knows comments, every kind of string literal,
    /// preprocessor lines, numbers and words, and makes two cheap guesses about names: the one
    /// after <c>class</c>, <c>struct</c>, <c>new</c> and the like is a type, and a name followed by
    /// an opening bracket is a call.
    /// <para>
    /// Three things carry from line to line: a block comment, a verbatim string, and a raw string
    /// (for which the number of quotes that opened it is remembered too).
    /// </para>
    /// </remarks>
    public sealed class CSharpTokenizer : ILineTokenizer
    {
        #region Fields

        /// <summary>A shared instance. The tokenizer keeps no state between calls.</summary>
        public static readonly CSharpTokenizer Instance = new CSharpTokenizer();

        private const long None = 0;
        private const long BlockComment = 1;
        private const long VerbatimString = 2;
        private const long RawString = 3;

        private const int KindMask = 0xFF;
        private const int QuoteShift = 8;

        internal static readonly WordSet Keywords = new WordSet(
            "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
            "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
            "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
            "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
            "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
            "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
            "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true",
            "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual",
            "void", "volatile", "while",
            // Contextual keywords. They are legal identifiers, but in practice they are far more
            // often the keyword, and colouring a rare variable named "var" is the lesser mistake.
            "add", "and", "async", "await", "dynamic", "get", "global", "init", "nameof", "nint",
            "not", "notnull", "nuint", "or", "partial", "record", "remove", "required", "set",
            "unmanaged", "var", "when", "where", "with", "yield");

        private static readonly WordSet TypeIntroducers = new WordSet("class", "struct", "interface", "enum", "record", "new");

        #endregion

        #region Properties

        public LineState InitialState => default;

        #endregion

        #region Methods

        public LineState TokenizeLine(ReadOnlySpan<char> line, LineState stateAtLineStart, List<Token> tokens)
        {
            int length = line.Length;
            long state = stateAtLineStart.Value;

            var i = 0;
            var sawToken = false;
            var afterDot = false;
            var typeNext = false;

            switch (state & KindMask)
            {
                case BlockComment:
                    i = ReadBlockComment(line, 0, ref state);
                    Add(tokens, 0, i, TokenKind.Comment);
                    sawToken = true;
                    break;
                case VerbatimString:
                    i = ReadVerbatimBody(line, 0, ref state);
                    Add(tokens, 0, i, TokenKind.String);
                    sawToken = true;
                    break;
                case RawString:
                    i = ReadRawBody(line, 0, (int)(state >> QuoteShift), ref state);
                    Add(tokens, 0, i, TokenKind.String);
                    sawToken = true;
                    break;
            }

            while (i < length)
            {
                char c = line[i];

                if (c == ' ' || c == '\t')
                {
                    i++;
                    continue;
                }

                if (c == '#' && !sawToken)
                {
                    Add(tokens, i, length - i, TokenKind.Preprocessor);
                    break;
                }

                if (c == '/' && i + 1 < length && line[i + 1] == '/')
                {
                    Add(tokens, i, length - i, TokenKind.Comment);
                    break;
                }

                if (c == '/' && i + 1 < length && line[i + 1] == '*')
                {
                    state = BlockComment;

                    int end = ReadBlockComment(line, i + 2, ref state);

                    Add(tokens, i, end - i, TokenKind.Comment);
                    i = end;
                    sawToken = true;
                    continue;
                }

                if (IsIdentifierStart(c) || (c == '@' && i + 1 < length && IsIdentifierStart(line[i + 1])))
                {
                    int wordStart = c == '@' ? i + 1 : i;
                    int end = wordStart + 1;

                    while (end < length && IsIdentifierPart(line[end])) end++;

                    ReadOnlySpan<char> word = line.Slice(wordStart, end - wordStart);

                    // A leading @ makes any word an ordinary identifier, keyword or not.
                    Add(tokens, i, end - i, Classify(line, word, end, c == '@', afterDot, ref typeNext));

                    i = end;
                    sawToken = true;
                    afterDot = false;
                    continue;
                }

                typeNext = false;

                if (c == '"' || c == '$' || c == '@')
                {
                    int end = ReadStringLiteral(line, i, ref state, out bool unterminated);

                    if (end > i)
                    {
                        Add(tokens, i, end - i, unterminated ? TokenKind.UnterminatedString : TokenKind.String);
                        i = end;
                        sawToken = true;
                        afterDot = false;
                        continue;
                    }

                    // A stray $ or @ that does not start a string.
                    Add(tokens, i, 1, TokenKind.Error);
                    i++;
                }
                else if (c == '\'')
                {
                    int end = ReadCharLiteral(line, i);

                    // A literal that was never closed comes back as the lone quote.
                    Add(tokens, i, end - i, end - i < 2 ? TokenKind.UnterminatedString : TokenKind.String);
                    i = end;
                }
                else if (IsDigit(c) || (c == '.' && i + 1 < length && IsDigit(line[i + 1])))
                {
                    int end = ReadNumber(line, i);

                    Add(tokens, i, end - i, TokenKind.Number);
                    i = end;
                }
                else if (IsPunctuation(c))
                {
                    Add(tokens, i, 1, TokenKind.Punctuation);
                    i++;

                    sawToken = true;
                    afterDot = c == '.';
                    continue;
                }
                else if (IsOperator(c))
                {
                    int end = i + 1;

                    // Stop before a comment so "x=//note" still gets its comment.
                    while (end < length && IsOperator(line[end]) &&
                           !(line[end] == '/' && end + 1 < length && (line[end + 1] == '/' || line[end + 1] == '*')))
                    {
                        end++;
                    }

                    Add(tokens, i, end - i, TokenKind.Operator);
                    i = end;
                }
                else
                {
                    Add(tokens, i, 1, TokenKind.Error);
                    i++;
                }

                sawToken = true;
                afterDot = false;
            }

            return new LineState(state);
        }

        /// <summary>True when a line that ended in this state ended inside a block comment.</summary>
        internal static bool IsInsideComment(LineState state)
        {
            return (state.Value & KindMask) == BlockComment;
        }

        private static TokenKind Classify(ReadOnlySpan<char> line, ReadOnlySpan<char> word, int end, bool verbatim, bool afterDot, ref bool typeNext)
        {
            if (typeNext)
            {
                typeNext = false;

                if (verbatim || !Keywords.Contains(word)) return TokenKind.Type;

                // A keyword can stand where the type name was expected: "new int[4]" ends the
                // wait, while "record struct Point" only moves it along one word.
                typeNext = TypeIntroducers.Contains(word);
                return TokenKind.Keyword;
            }

            if (afterDot) return IsCall(line, end) ? TokenKind.Function : TokenKind.Identifier;

            if (!verbatim && Keywords.Contains(word))
            {
                typeNext = TypeIntroducers.Contains(word);
                return TokenKind.Keyword;
            }

            return IsCall(line, end) ? TokenKind.Function : TokenKind.Identifier;
        }

        /// <summary>
        /// Reads on from inside a block comment.
        /// </summary>
        /// <returns>The column just past the comment, or the end of the line when it runs on.</returns>
        private static int ReadBlockComment(ReadOnlySpan<char> line, int from, ref long state)
        {
            for (int i = from; i + 1 < line.Length; i++)
            {
                if (line[i] != '*' || line[i + 1] != '/') continue;

                state = None;
                return i + 2;
            }

            state = BlockComment;
            return line.Length;
        }

        /// <summary>
        /// Reads a string literal with whatever prefix it has: none, <c>$</c>, <c>@</c>, both in
        /// either order, or several <c>$</c> before a raw string.
        /// </summary>
        /// <returns>The column just past the literal, or <paramref name="start"/> when no string
        /// starts there.</returns>
        private static int ReadStringLiteral(ReadOnlySpan<char> line, int start, ref long state, out bool unterminated)
        {
            int length = line.Length;
            int i = start;

            unterminated = false;

            var verbatim = false;
            var interpolated = false;

            while (i < length && (line[i] == '$' || line[i] == '@'))
            {
                if (line[i] == '@') verbatim = true;
                else interpolated = true;

                i++;
            }

            if (i >= length || line[i] != '"') return start;

            var quotes = 0;

            while (i + quotes < length && line[i + quotes] == '"') quotes++;

            if (quotes >= 3 && !verbatim)
            {
                // The closing run on the same line makes it a one-line raw string.
                return ReadRawBody(line, i + quotes, quotes, ref state);
            }

            if (verbatim) return ReadVerbatimBody(line, i + 1, ref state);

            return ReadRegularBody(line, i + 1, interpolated, out unterminated);
        }

        /// <summary>
        /// Reads an ordinary string, which ends at its closing quote or at the end of the line.
        /// </summary>
        /// <remarks>
        /// In an interpolated string a quote inside a hole does not close the literal, as in
        /// <c>$"{names["first"]}"</c>, so holes are tracked and strings inside them skipped.
        /// </remarks>
        private static int ReadRegularBody(ReadOnlySpan<char> line, int from, bool interpolated, out bool unterminated)
        {
            int length = line.Length;
            int i = from;
            var holeDepth = 0;

            unterminated = false;

            while (i < length)
            {
                char c = line[i];

                if (c == '\\')
                {
                    i += 2;
                    continue;
                }

                if (interpolated && c == '{')
                {
                    if (holeDepth == 0 && i + 1 < length && line[i + 1] == '{')
                    {
                        i += 2;
                        continue;
                    }

                    holeDepth++;
                }
                else if (interpolated && c == '}' && holeDepth > 0)
                {
                    holeDepth--;
                }
                else if (c == '"')
                {
                    if (holeDepth == 0) return i + 1;

                    // A nested string inside a hole: skip to its own closing quote.
                    i++;

                    while (i < length && line[i] != '"')
                    {
                        i += line[i] == '\\' ? 2 : 1;
                    }
                }

                i++;
            }

            unterminated = true;
            return length;
        }

        /// <summary>
        /// Reads on from inside a verbatim string, where a doubled quote is a quote and a single
        /// one closes the literal.
        /// </summary>
        private static int ReadVerbatimBody(ReadOnlySpan<char> line, int from, ref long state)
        {
            int length = line.Length;
            int i = from;

            while (i < length)
            {
                if (line[i] != '"')
                {
                    i++;
                    continue;
                }

                if (i + 1 < length && line[i + 1] == '"')
                {
                    i += 2;
                    continue;
                }

                state = None;
                return i + 1;
            }

            state = VerbatimString;
            return length;
        }

        /// <summary>
        /// Reads on from inside a raw string, which closes at a run of at least as many quotes as
        /// opened it.
        /// </summary>
        private static int ReadRawBody(ReadOnlySpan<char> line, int from, int quotes, ref long state)
        {
            int length = line.Length;
            int i = from;

            while (i < length)
            {
                if (line[i] != '"')
                {
                    i++;
                    continue;
                }

                int run = i;

                while (run < length && line[run] == '"') run++;

                if (run - i >= quotes)
                {
                    state = None;
                    return run;
                }

                i = run;
            }

            state = RawString | ((long)quotes << QuoteShift);
            return length;
        }

        private static int ReadCharLiteral(ReadOnlySpan<char> line, int start)
        {
            int length = line.Length;
            int i = start + 1;

            if (i < length && line[i] == '\\') i += 2;
            else i++;

            // Escapes such as 'A' run longer than one character; give up after a few rather
            // than swallow the rest of the line when the quote is not a literal at all.
            int limit = Math.Min(length, start + 12);

            while (i < limit && line[i] != '\'') i++;

            if (i < length && line[i] == '\'') return i + 1;

            return Math.Min(start + 1, length);
        }

        private static int ReadNumber(ReadOnlySpan<char> line, int start)
        {
            int length = line.Length;
            int i = start;

            bool radix = line[start] == '0' && start + 1 < length &&
                         (line[start + 1] == 'x' || line[start + 1] == 'X' ||
                          line[start + 1] == 'b' || line[start + 1] == 'B');

            while (i < length)
            {
                char c = line[i];

                if (char.IsLetterOrDigit(c) || c == '_')
                {
                    i++;
                    continue;
                }

                // A dot belongs to the number only when a digit follows, so "1.ToString()" and the
                // range "1..2" are left for the punctuation to claim.
                if (c == '.' && !radix && i + 1 < length && IsDigit(line[i + 1]))
                {
                    i++;
                    continue;
                }

                if ((c == '+' || c == '-') && !radix && i > start && (line[i - 1] == 'e' || line[i - 1] == 'E'))
                {
                    i++;
                    continue;
                }

                break;
            }

            return i;
        }

        private static bool IsCall(ReadOnlySpan<char> line, int from)
        {
            while (from < line.Length && (line[from] == ' ' || line[from] == '\t')) from++;

            return from < line.Length && line[from] == '(';
        }

        private static bool IsDigit(char c)
        {
            return c >= '0' && c <= '9';
        }

        private static bool IsIdentifierStart(char c)
        {
            return c == '_' || char.IsLetter(c);
        }

        private static bool IsIdentifierPart(char c)
        {
            return c == '_' || char.IsLetterOrDigit(c);
        }

        private static bool IsPunctuation(char c)
        {
            switch (c)
            {
                case '(':
                case ')':
                case '[':
                case ']':
                case '{':
                case '}':
                case ',':
                case ';':
                case '.':
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsOperator(char c)
        {
            switch (c)
            {
                case '+':
                case '-':
                case '*':
                case '/':
                case '%':
                case '=':
                case '<':
                case '>':
                case '!':
                case '&':
                case '|':
                case '^':
                case '~':
                case '?':
                case ':':
                    return true;
                default:
                    return false;
            }
        }

        private static void Add(List<Token> tokens, int start, int length, TokenKind kind)
        {
            if (tokens != null && length > 0) tokens.Add(new Token(start, length, kind));
        }

        #endregion
    }
}
