using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;

namespace Hitbox.Code.Tests
{
    /// <summary>
    /// Helpers shared by the tokenizer tests.
    /// </summary>
    internal static class TokenTestUtility
    {
        #region Methods

        /// <summary>
        /// Tokenizes source and writes the result as <c>Kind:text</c> pairs separated by spaces,
        /// with <c>|</c> between lines, which keeps expected values readable in a test.
        /// </summary>
        public static string Describe(ILineTokenizer tokenizer, string source)
        {
            var builder = new StringBuilder();
            var tokens = new List<Token>();

            string[] lines = source.Split('\n');
            LineState state = tokenizer.InitialState;

            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0) builder.Append(" | ");

                tokens.Clear();
                state = tokenizer.TokenizeLine(lines[i].AsSpan(), state, tokens);

                for (var t = 0; t < tokens.Count; t++)
                {
                    if (t > 0) builder.Append(' ');

                    builder.Append(tokens[t].Kind.Name).Append(':').Append(lines[i], tokens[t].Start, tokens[t].Length);
                }
            }

            return builder.ToString();
        }

        /// <summary>The tokenizer state after the last line of <paramref name="source"/>.</summary>
        public static LineState EndState(ILineTokenizer tokenizer, string source)
        {
            LineState state = tokenizer.InitialState;

            foreach (string line in source.Split('\n'))
            {
                state = tokenizer.TokenizeLine(line.AsSpan(), state, null);
            }

            return state;
        }

        /// <summary>
        /// Checks that every line's tokens are in order, do not overlap and stay inside the line.
        /// </summary>
        public static void AssertWellFormed(ILineTokenizer tokenizer, string source)
        {
            var tokens = new List<Token>();
            LineState state = tokenizer.InitialState;

            foreach (string line in source.Split('\n'))
            {
                tokens.Clear();
                state = tokenizer.TokenizeLine(line.AsSpan(), state, tokens);

                var previousEnd = 0;

                foreach (Token token in tokens)
                {
                    Assert.Greater(token.Length, 0, "Empty token in: " + line);
                    Assert.GreaterOrEqual(token.Start, previousEnd, "Overlapping tokens in: " + line);
                    Assert.LessOrEqual(token.End, line.Length, "Token runs past the end of: " + line);

                    previousEnd = token.End;
                }
            }
        }

        /// <summary>
        /// Applies random edits to a document and checks after each one that the incrementally
        /// maintained tokens equal the tokens of the same text tokenized from scratch.
        /// </summary>
        public static void AssertIncrementalMatchesFull(ILineTokenizer tokenizer, string corpus, string[] fragments, int seed, int edits)
        {
            var random = new Random(seed);
            var document = new CodeDocument(corpus);

            using var store = new LineTokenStore(document, tokenizer);

            for (var step = 0; step < edits; step++)
            {
                int start = random.Next(document.Length + 1);
                int oldLength = random.Next(3) == 0 ? random.Next(Math.Min(24, document.Length - start) + 1) : 0;
                string newText = random.Next(4) == 0 ? string.Empty : fragments[random.Next(fragments.Length)];

                document.Apply(new TextChange(start, oldLength, newText));

                using var full = new LineTokenStore(new CodeDocument(document.GetText()), tokenizer);

                Assert.AreEqual(full.LineCount, store.LineCount, "Line count after edit " + step);

                for (var line = 0; line < full.LineCount; line++)
                {
                    Assert.AreEqual(full.GetEndState(line), store.GetEndState(line), "End state of line " + line + " after edit " + step);
                    CollectionAssert.AreEqual(full.GetTokens(line), store.GetTokens(line), "Tokens of line " + line + " after edit " + step);
                }
            }
        }

        #endregion
    }
}
