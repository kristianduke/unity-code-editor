using System;
using System.Collections.Generic;

namespace Hitbox.Code
{
    /// <summary>
    /// The tokens of every line of a document, kept current as the document is edited.
    /// </summary>
    /// <remarks>
    /// After an edit only the lines it touched are tokenized again, and then as many following
    /// lines as it takes for the end-of-line state to settle back to what it was. Typing inside a
    /// function re-tokenizes one line; opening a block comment re-tokenizes down to where the
    /// comment closes, which is exactly the part whose colours changed.
    /// </remarks>
    public sealed class LineTokenStore : IDisposable
    {
        #region Fields

        private static readonly Token[] NoTokens = Array.Empty<Token>();

        private readonly CodeDocument _document;
        private readonly ILineTokenizer _tokenizer;
        private readonly List<Entry> _entries = new List<Entry>();
        private readonly List<Token> _scratch = new List<Token>();

        #endregion

        #region Events

        /// <summary>
        /// Raised after an edit with the first and last line whose tokens may have changed, both
        /// inclusive and in terms of the document after the edit.
        /// </summary>
        public event Action<int, int> LinesChanged;

        #endregion

        #region Properties

        /// <summary>The document being followed.</summary>
        public CodeDocument Document => _document;

        /// <summary>Number of lines held, always equal to the document's.</summary>
        public int LineCount => _entries.Count;

        #endregion

        #region Methods

        /// <summary>The tokens of one line, in order. Columns are relative to the line.</summary>
        public IReadOnlyList<Token> GetTokens(int line)
        {
            return _entries[line].Tokens;
        }

        /// <summary>The tokenizer state at the end of one line.</summary>
        public LineState GetEndState(int line)
        {
            return _entries[line].EndState;
        }

        /// <summary>The tokenizer state at the start of one line.</summary>
        public LineState GetStartState(int line)
        {
            return line == 0 ? _tokenizer.InitialState : _entries[line - 1].EndState;
        }

        /// <summary>Tokenizes the whole document again from the top.</summary>
        public void RetokenizeAll()
        {
            _entries.Clear();

            int count = _document.LineCount;
            LineState state = _tokenizer.InitialState;

            for (var line = 0; line < count; line++)
            {
                _entries.Add(default);
                state = Tokenize(line, state);
            }

            LinesChanged?.Invoke(0, count - 1);
        }

        /// <summary>Stops following the document.</summary>
        public void Dispose()
        {
            _document.Changed -= OnDocumentChanged;
        }

        private void OnDocumentChanged(CodeDocument document, TextChange change)
        {
            int newCount = document.LineCount;
            int inserted = CountLineBreaks(change.NewText);

            // The change does not carry the removed text, but the line counts on either side of it
            // say how many line breaks it held.
            int removed = inserted - (newCount - _entries.Count);
            int first = document.GetPosition(change.Start).Line;

            if (removed < 0 || first + removed >= _entries.Count)
            {
                // Only reachable if an edit was missed; start again rather than index out of range.
                RetokenizeAll();
                return;
            }

            LineState stateAfterOld = _entries[first + removed].EndState;

            _entries.RemoveRange(first, removed + 1);

            _entries.InsertRange(first, new Entry[inserted + 1]);

            LineState state = GetStartState(first);
            int line = first;
            int lastEdited = first + inserted;

            for (; line <= lastEdited; line++)
            {
                state = Tokenize(line, state);
            }

            // Lines below the edit were tokenized from the old state. They only need redoing while
            // the state flowing into them differs from the one they were built on.
            LineState expected = stateAfterOld;

            while (line < newCount && state != expected)
            {
                expected = _entries[line].EndState;
                state = Tokenize(line, state);
                line++;
            }

            LinesChanged?.Invoke(first, line - 1);
        }

        private LineState Tokenize(int line, LineState state)
        {
            TextSpan span = _document.GetLineSpan(line);

            _scratch.Clear();

            LineState end = _tokenizer.TokenizeLine(_document.GetText().AsSpan(span.Start, span.Length), state, _scratch);

            _entries[line] = new Entry(_scratch.Count == 0 ? NoTokens : _scratch.ToArray(), end);
            return end;
        }

        private static int CountLineBreaks(string text)
        {
            var count = 0;

            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') count++;
            }

            return count;
        }

        #endregion

        #region Constructors

        /// <summary>
        /// Tokenizes <paramref name="document"/> and starts following its edits.
        /// </summary>
        public LineTokenStore(CodeDocument document, ILineTokenizer tokenizer)
        {
            _document = document ?? throw new ArgumentNullException(nameof(document));
            _tokenizer = tokenizer ?? throw new ArgumentNullException(nameof(tokenizer));

            RetokenizeAll();

            _document.Changed += OnDocumentChanged;
        }

        #endregion

        #region Types

        private readonly struct Entry
        {
            public readonly Token[] Tokens;
            public readonly LineState EndState;

            public Entry(Token[] tokens, LineState endState)
            {
                Tokens = tokens ?? NoTokens;
                EndState = endState;
            }
        }

        #endregion
    }
}
