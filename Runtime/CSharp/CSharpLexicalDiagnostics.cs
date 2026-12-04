using System;
using System.Collections.Generic;

namespace Hitbox.Code.CSharp
{
    /// <summary>
    /// What can be said about C# source without a compiler: brackets that do not pair up and
    /// literals and comments left open.
    /// </summary>
    /// <remarks>
    /// Conditional compilation needs care. Each branch of an <c>#if</c> may open a brace that
    /// one shared line closes, which is correct code that would count as unbalanced if every
    /// branch were read. So only the first branch of each <c>#if</c> is read and the
    /// <c>#elif</c> and <c>#else</c> branches are passed over. That can miss a mistake in a
    /// later branch; it cannot invent one.
    /// </remarks>
    internal sealed class CSharpLexicalDiagnostics : LexicalDiagnosticProvider
    {
        #region Fields

        // One entry for each #if that is open: whether the text around it was being passed over.
        private readonly List<bool> _enclosing = new List<bool>();

        private bool _passingOver;

        #endregion

        #region Methods

        protected override void Begin(DocumentSnapshot snapshot)
        {
            _enclosing.Clear();
            _passingOver = false;
        }

        protected override bool AnalyzeLine(in LexicalLine line, List<CodeDiagnostic> output)
        {
            IReadOnlyList<Token> tokens = line.Tokens;

            var directive = -1;

            for (var i = 0; i < tokens.Count && directive < 0; i++)
            {
                if (tokens[i].Kind == TokenKind.Preprocessor) directive = i;
                else if (tokens[i].Kind != TokenKind.Comment) break;
            }

            if (directive < 0) return !_passingOver;

            ReadOnlySpan<char> name = ReadDirectiveName(line.Text, tokens[directive].Start);

            if (name.SequenceEqual("if".AsSpan()))
            {
                _enclosing.Add(_passingOver);
            }
            else if (name.SequenceEqual("elif".AsSpan()) || name.SequenceEqual("else".AsSpan()))
            {
                if (_enclosing.Count > 0) _passingOver = true;
            }
            else if (name.SequenceEqual("endif".AsSpan()) && _enclosing.Count > 0)
            {
                _passingOver = _enclosing[_enclosing.Count - 1];
                _enclosing.RemoveAt(_enclosing.Count - 1);
            }

            // A directive line holds nothing the built-in checks are meant for.
            return false;
        }

        protected override string DescribeUnfinished(LineState endState)
        {
            return CSharpTokenizer.IsInsideComment(endState) ? "This comment is never closed." : "This string is never closed.";
        }

        private static ReadOnlySpan<char> ReadDirectiveName(ReadOnlySpan<char> text, int hash)
        {
            int start = hash + 1;

            while (start < text.Length && (text[start] == ' ' || text[start] == '\t')) start++;

            int end = start;

            while (end < text.Length && char.IsLetter(text[end])) end++;

            return text.Slice(start, end - start);
        }

        #endregion

        #region Constructors

        public CSharpLexicalDiagnostics() : base(CSharpTokenizer.Instance, CSharpLanguage.Instance.Configuration)
        {
        }

        #endregion
    }
}
