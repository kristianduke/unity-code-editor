using System;
using System.Collections.Generic;

namespace Hitbox.Code.Python
{
    /// <summary>
    /// Colours Python source, a line at a time.
    /// </summary>
    /// <remarks>
    /// Written by hand rather than borrowed from the interpreter so that highlighting works on
    /// every platform and with no interpreter installed at all. It is a lexer, not a parser: it
    /// knows strings, comments, numbers and words, and makes two cheap guesses about names (the one
    /// after <c>def</c> or <c>class</c>, and anything followed by an opening bracket is a call).
    /// <para>
    /// The only thing carried from line to line is an unfinished string: either a triple-quoted
    /// one, or a single-quoted one whose line ended in a backslash.
    /// </para>
    /// </remarks>
    public sealed class PythonTokenizer : ILineTokenizer
    {
        #region Fields

        /// <summary>A shared instance. The tokenizer keeps no state between calls.</summary>
        public static readonly PythonTokenizer Instance = new PythonTokenizer();

        private const long None = 0;
        private const long TripleSingle = 1;
        private const long TripleDouble = 2;
        private const long ContinuedSingle = 3;
        private const long ContinuedDouble = 4;

        internal static readonly WordSet Keywords = new WordSet(
            "False", "None", "True", "and", "as", "assert", "async", "await", "break", "class",
            "continue", "def", "del", "elif", "else", "except", "finally", "for", "from", "global",
            "if", "import", "in", "is", "lambda", "nonlocal", "not", "or", "pass", "raise", "return",
            "try", "while", "with", "yield");

        internal static readonly WordSet Builtins = new WordSet(
            "abs", "all", "any", "bin", "bool", "bytes", "callable", "chr", "classmethod", "dict",
            "dir", "divmod", "enumerate", "eval", "exec", "filter", "float", "getattr", "globals",
            "hasattr", "hash", "hex", "id", "input", "int", "isinstance", "issubclass", "iter", "len",
            "list", "map", "max", "min", "next", "object", "oct", "open", "ord", "pow", "print",
            "property", "range", "repr", "reversed", "round", "set", "setattr", "slice", "sorted",
            "staticmethod", "str", "sum", "super", "tuple", "type", "zip", "self", "cls",
            "Exception", "BaseException", "ValueError", "TypeError", "KeyError", "IndexError",
            "AttributeError", "NameError", "RuntimeError", "StopIteration", "AssertionError",
            "ImportError", "NotImplementedError", "ZeroDivisionError", "OSError");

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
            var pending = Pending.None;

            if (state != None)
            {
                char quote = state == TripleSingle || state == ContinuedSingle ? '\'' : '"';
                bool triple = state == TripleSingle || state == TripleDouble;

                i = ReadStringBody(line, 0, quote, triple, out state, out bool unterminated);
                Add(tokens, 0, i, unterminated ? TokenKind.UnterminatedString : TokenKind.String);
                sawToken = true;
            }

            while (i < length)
            {
                char c = line[i];

                if (c == ' ' || c == '\t')
                {
                    i++;
                    continue;
                }

                if (c == '#')
                {
                    Add(tokens, i, length - i, TokenKind.Comment);
                    break;
                }

                if (IsIdentifierStart(c))
                {
                    int end = i + 1;

                    while (end < length && IsIdentifierPart(line[end])) end++;

                    ReadOnlySpan<char> word = line.Slice(i, end - i);

                    if (end < length && IsQuote(line[end]) && IsStringPrefix(word))
                    {
                        int stringEnd = ReadString(line, end, out state, out bool unterminated);

                        Add(tokens, i, stringEnd - i, unterminated ? TokenKind.UnterminatedString : TokenKind.String);
                        i = stringEnd;
                    }
                    else
                    {
                        Add(tokens, i, end - i, Classify(line, word, end, afterDot, ref pending));
                        i = end;
                    }

                    sawToken = true;
                    afterDot = false;
                    continue;
                }

                // Anything other than a name ends the wait for the name after "def" or "class".
                pending = Pending.None;

                if (IsQuote(c))
                {
                    int end = ReadString(line, i, out state, out bool unterminated);

                    Add(tokens, i, end - i, unterminated ? TokenKind.UnterminatedString : TokenKind.String);
                    i = end;
                }
                else if (IsDigit(c) || (c == '.' && i + 1 < length && IsDigit(line[i + 1])))
                {
                    int end = ReadNumber(line, i);

                    Add(tokens, i, end - i, TokenKind.Number);
                    i = end;
                }
                else if (c == '@' && !sawToken)
                {
                    int end = i + 1;

                    while (end < length && (IsIdentifierPart(line[end]) || line[end] == '.')) end++;

                    Add(tokens, i, end - i, TokenKind.Decorator);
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

                    while (end < length && IsOperator(line[end])) end++;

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

        private static TokenKind Classify(ReadOnlySpan<char> line, ReadOnlySpan<char> word, int end, bool afterDot, ref Pending pending)
        {
            if (pending != Pending.None)
            {
                TokenKind declared = pending == Pending.Function ? TokenKind.Function : TokenKind.Type;

                pending = Pending.None;
                return declared;
            }

            // After a dot the word is an attribute, whatever it happens to be called elsewhere.
            if (afterDot) return IsCall(line, end) ? TokenKind.Function : TokenKind.Identifier;

            if (Keywords.Contains(word))
            {
                if (word.SequenceEqual("def".AsSpan())) pending = Pending.Function;
                else if (word.SequenceEqual("class".AsSpan())) pending = Pending.Type;

                return TokenKind.Keyword;
            }

            if (Builtins.Contains(word)) return TokenKind.Builtin;

            return IsCall(line, end) ? TokenKind.Function : TokenKind.Identifier;
        }

        /// <summary>
        /// Reads a string that opens at <paramref name="quoteIndex"/>.
        /// </summary>
        /// <returns>The column just past the string, or the end of the line when it runs on.</returns>
        private static int ReadString(ReadOnlySpan<char> line, int quoteIndex, out long state, out bool unterminated)
        {
            char quote = line[quoteIndex];
            bool triple = quoteIndex + 2 < line.Length && line[quoteIndex + 1] == quote && line[quoteIndex + 2] == quote;

            return ReadStringBody(line, quoteIndex + (triple ? 3 : 1), quote, triple, out state, out unterminated);
        }

        /// <summary>
        /// Reads on from inside a string until its closing quote or the end of the line.
        /// </summary>
        /// <remarks>
        /// A backslash skips the character after it in every kind of string. That is right even for
        /// raw strings, where the backslash stays in the value but still stops a quote from closing
        /// the literal.
        /// </remarks>
        private static int ReadStringBody(ReadOnlySpan<char> line, int from, char quote, bool triple, out long state, out bool unterminated)
        {
            int length = line.Length;
            int i = from;

            unterminated = false;

            while (i < length)
            {
                char c = line[i];

                if (c == '\\')
                {
                    if (i == length - 1)
                    {
                        state = quote == '\'' ? (triple ? TripleSingle : ContinuedSingle) : (triple ? TripleDouble : ContinuedDouble);
                        return length;
                    }

                    i += 2;
                    continue;
                }

                if (c == quote)
                {
                    if (!triple)
                    {
                        state = None;
                        return i + 1;
                    }

                    if (i + 2 < length && line[i + 1] == quote && line[i + 2] == quote)
                    {
                        state = None;
                        return i + 3;
                    }
                }

                i++;
            }

            // A single-quoted string that reaches the end of the line is an error in Python, and
            // the next line is code again. Only a triple-quoted one carries on.
            state = triple ? (quote == '\'' ? TripleSingle : TripleDouble) : None;
            unterminated = !triple;
            return length;
        }

        private static int ReadNumber(ReadOnlySpan<char> line, int start)
        {
            int length = line.Length;
            int i = start;

            bool radix = line[start] == '0' && start + 1 < length &&
                         (line[start + 1] == 'x' || line[start + 1] == 'X' ||
                          line[start + 1] == 'o' || line[start + 1] == 'O' ||
                          line[start + 1] == 'b' || line[start + 1] == 'B');

            while (i < length)
            {
                char c = line[i];

                if (char.IsLetterOrDigit(c) || c == '_')
                {
                    i++;
                    continue;
                }

                if (c == '.' && !radix && (i == start || i + 1 >= length || !IsIdentifierStart(line[i + 1])))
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

        private static bool IsStringPrefix(ReadOnlySpan<char> word)
        {
            if (word.Length > 2) return false;

            for (var i = 0; i < word.Length; i++)
            {
                char c = char.ToLowerInvariant(word[i]);

                if (c != 'r' && c != 'b' && c != 'f' && c != 'u') return false;
            }

            return true;
        }

        private static bool IsQuote(char c)
        {
            return c == '\'' || c == '"';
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
                case ':':
                case ';':
                case '.':
                case '\\':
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
                case '@':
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

        #region Types

        /// <summary>What the next name on the line is known to be, from the keyword before it.</summary>
        private enum Pending
        {
            None,
            Function,
            Type
        }

        #endregion
    }
}
