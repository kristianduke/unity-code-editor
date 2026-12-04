using System;
using System.Collections.Generic;

namespace Hitbox.Code.Python
{
    /// <summary>
    /// What can be said about Python source without an interpreter: the checks every language
    /// gets, plus Python's own rules about indentation.
    /// </summary>
    /// <remarks>
    /// Indentation is syntax in Python, and the mistakes are easy to make and hard to see, a
    /// tab among spaces most of all. The rules checked here are the interpreter's own: a block
    /// must be indented after a colon, nothing else may be, and a line that steps back must
    /// land on a level that is still open. Lines inside brackets or strings, lines joined to
    /// the one before by a backslash, and lines with only a comment are exempt, as they are in
    /// Python.
    /// </remarks>
    internal sealed class PythonLexicalDiagnostics : LexicalDiagnosticProvider
    {
        #region Fields

        // Python measures a tab as reaching the next multiple of eight, whatever the editor shows.
        private const int PythonTabStop = 8;

        private readonly List<int> _levels = new List<int>();

        private bool _joined;
        private bool _blockExpected;
        private int _colonOffset;
        private char _indentCharacter;

        #endregion

        #region Methods

        protected override void Begin(DocumentSnapshot snapshot)
        {
            _levels.Clear();
            _levels.Add(0);

            _joined = false;
            _blockExpected = false;
            _colonOffset = 0;
            _indentCharacter = '\0';
        }

        protected override bool AnalyzeLine(in LexicalLine line, List<CodeDiagnostic> output)
        {
            IReadOnlyList<Token> tokens = line.Tokens;

            int first = -1, last = -1;
            int depth = line.BracketDepth;

            for (var i = 0; i < tokens.Count; i++)
            {
                Token token = tokens[i];

                if (token.Kind == TokenKind.Comment) continue;

                if (first < 0) first = i;

                last = i;

                if (token.Kind != TokenKind.Punctuation) continue;

                switch (line.Text[token.Start])
                {
                    case '(':
                    case '[':
                    case '{':
                        depth++;
                        break;
                    case ')':
                    case ']':
                    case '}':
                        if (depth > 0) depth--;
                        break;
                }
            }

            // Nothing but whitespace or a comment: Python does not look at such a line.
            if (first < 0)
            {
                _joined = false;
                return true;
            }

            bool startsStatement = line.StartState == default && line.BracketDepth == 0 && !_joined;

            if (startsStatement) CheckIndentation(line, tokens[first], output);

            Token end = tokens[last];
            char final = line.Text[end.End - 1];
            bool punctuation = end.Kind == TokenKind.Punctuation;

            _joined = punctuation && final == '\\';

            // A colon closes the line only outside brackets; inside them it belongs to a
            // slice, a dictionary or an annotation.
            _blockExpected = punctuation && final == ':' && depth == 0;
            _colonOffset = line.Start + end.Start;

            return true;
        }

        protected override string DescribeUnfinished(LineState endState)
        {
            return "This string is never closed.";
        }

        protected override void End(DocumentSnapshot snapshot, List<CodeDiagnostic> output)
        {
            if (_blockExpected) output.Add(Error(new TextSpan(_colonOffset, 1), "Expected an indented block after this colon."));
        }

        private void CheckIndentation(in LexicalLine line, Token firstToken, List<CodeDiagnostic> output)
        {
            int column = firstToken.Start;
            ReadOnlySpan<char> text = line.Text;

            var width = 0;
            var tabs = false;
            var spaces = false;

            for (var i = 0; i < column; i++)
            {
                if (text[i] == '\t')
                {
                    width = (width / PythonTabStop + 1) * PythonTabStop;
                    tabs = true;
                }
                else if (text[i] == ' ')
                {
                    width++;
                    spaces = true;
                }
            }

            var indent = new TextSpan(line.Start, column);
            var statement = new TextSpan(line.Start + firstToken.Start, firstToken.Length);

            if (tabs && spaces)
            {
                output.Add(Warning(indent, "This line is indented with a mix of tabs and spaces."));
            }
            else if (tabs || spaces)
            {
                char character = tabs ? '\t' : ' ';

                if (_indentCharacter == '\0') _indentCharacter = character;
                else if (_indentCharacter != character)
                {
                    output.Add(Warning(indent, tabs
                        ? "This line is indented with tabs, but the lines above use spaces."
                        : "This line is indented with spaces, but the lines above use tabs."));
                }
            }

            int level = _levels[_levels.Count - 1];

            if (width > level)
            {
                if (!_blockExpected) output.Add(Error(indent, "Unexpected indent."));

                // Taken as a level either way, so the lines that follow it are not all reported.
                _levels.Add(width);
            }
            else
            {
                if (_blockExpected) output.Add(Error(statement, "Expected an indented block."));

                while (_levels[_levels.Count - 1] > width) _levels.RemoveAt(_levels.Count - 1);

                if (_levels[_levels.Count - 1] != width)
                {
                    output.Add(Error(column > 0 ? indent : statement, "Unindent does not match any outer indentation level."));
                    _levels.Add(width);
                }
            }

            _blockExpected = false;
        }

        #endregion

        #region Constructors

        public PythonLexicalDiagnostics() : base(PythonTokenizer.Instance, PythonLanguage.Instance.Configuration)
        {
        }

        #endregion
    }
}
